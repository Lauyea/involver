<#
.SYNOPSIS
    Data Protection 金鑰用 Key Vault 的 RSA Key 加密：檢查與設定 Azure（說明見 docs/azure-dataprotection.md）。

.DESCRIPTION
    網站把 Data Protection 金鑰（Antiforgery、登入 cookie、TempData 加密用）存在資料庫的 DataProtectionKeys 資料表，
    再用 Key Vault 的 RSA Key 加密（ProtectKeysWithAzureKeyVault），只拿到資料庫的人解不開。
    要在部署對應的 PR 之前完成，依序執行：

      Check   只讀取，不修改任何東西：Key Vault 的權限模式（RBAC 或存取原則）與殘留的存取原則、
              soft-delete 與 purge protection、網路限制、網站的受控識別與角色指派、
              你自己的角色、RSA Key 是否已存在、網站的設定。
      Setup   建立 RSA Key、指派網站的角色、設定網站的 DataProtection__KeyVaultKeyUri（網站會重新啟動）、
              開啟 purge protection（會再詢問一次，開啟後無法關閉）、刪除殘留的存取原則。
              可以重跑：已經完成的步驟會略過。先加 -WhatIf 看會做什麼。

    需要的模組：
      Install-Module Az.Accounts, Az.KeyVault, Az.Resources, Az.Websites -Scope CurrentUser

.EXAMPLE
    Connect-AzAccount
    ./docs/azure-dataprotection.ps1 -Phase Check -ResourceGroupName <rg> -WebAppName <web> -KeyVaultName <vault>

.EXAMPLE
    ./docs/azure-dataprotection.ps1 -Phase Setup -ResourceGroupName <rg> -WebAppName <web> -KeyVaultName <vault> -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    # 執行階段
    [Parameter(Mandatory)]
    [ValidateSet('Check', 'Setup')]
    [string] $Phase,

    # 網站所在的資源群組
    [Parameter(Mandatory)]
    [string] $ResourceGroupName,

    # 網站的 App Service 名稱
    [Parameter(Mandatory)]
    [string] $WebAppName,

    # 網站讀取設定用的 Key Vault（網站設定 KeyVaultName 的值）
    [Parameter(Mandatory)]
    [string] $KeyVaultName,

    # 用來加密 Data Protection 金鑰的 RSA Key 名稱
    [string] $KeyName = 'dataprotection'
)

$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# 共用
# ---------------------------------------------------------------------------

$context = Get-AzContext
if (-not $context) {
    throw '請先執行 Connect-AzAccount。'
}
# 先看清楚是哪個訂閱（要切換：Set-AzContext -Subscription <名稱或 ID>）
Write-Host "目前的訂閱：$($context.Subscription.Name)（$($context.Subscription.Id)）"

# 網站讀設定需要的角色（任一個）
$secretReadRoles = @('Key Vault Secrets User', 'Key Vault Secrets Officer', 'Key Vault Administrator')
# 網站加解密 Data Protection 金鑰需要 get、wrapKey、unwrapKey。
# Crypto Service Encryption User 剛好只有這三個權限；Crypto User 另外還能 encrypt、decrypt、sign
$keyWrapRole = 'Key Vault Crypto Service Encryption User'
$keyWrapRoles = @($keyWrapRole, 'Key Vault Crypto User', 'Key Vault Crypto Officer', 'Key Vault Administrator')
# 你自己建立 Key 需要的角色（任一個）
$keyCreateRoles = @('Key Vault Crypto Officer', 'Key Vault Administrator')
# 網站的設定名稱（appsettings 的 DataProtection:KeyVaultKeyUri）
$keyUriSettingName = 'DataProtection__KeyVaultKeyUri'

$vault = Get-AzKeyVault -VaultName $KeyVaultName
if (-not $vault) {
    throw "找不到 Key Vault：$KeyVaultName（確認目前的訂閱是否正確）。"
}
$vaultId = $vault.ResourceId
$isRbac = [bool]$vault.EnableRbacAuthorization
# 不帶版本的網址：Key 輪替後網站自動用新版本加密，舊版本仍可解密
$keyUri = "$($vault.VaultUri.TrimEnd('/'))/keys/$KeyName"
$keyScope = "$vaultId/keys/$KeyName"

$webApp = Get-AzWebApp -ResourceGroupName $ResourceGroupName -Name $WebAppName
$settings = @{}
foreach ($setting in $webApp.SiteConfig.AppSettings) {
    $settings[$setting.Name] = $setting.Value
}

<#
.SYNOPSIS
    網站的受控識別（系統指派與使用者指派）
#>
function Get-WebAppIdentity {
    $identities = @()
    if ($webApp.Identity -and $webApp.Identity.PrincipalId) {
        $identities += [pscustomobject]@{ 類型 = '系統指派'; PrincipalId = $webApp.Identity.PrincipalId; ClientId = '' }
    }
    if ($webApp.Identity -and $webApp.Identity.UserAssignedIdentities) {
        foreach ($entry in $webApp.Identity.UserAssignedIdentities.GetEnumerator()) {
            $identities += [pscustomobject]@{
                類型        = "使用者指派：$(($entry.Key -split '/')[-1])"
                PrincipalId = $entry.Value.PrincipalId
                ClientId    = $entry.Value.ClientId
            }
        }
    }
    return $identities
}

<#
.SYNOPSIS
    網站存取 Key Vault 用的身分的 ObjectId，判斷方式和 DefaultAzureCredential 相同：
    有 AZURE_CLIENT_SECRET 時是服務主體；有 AZURE_CLIENT_ID 時是那個使用者指派識別；否則是系統指派識別。
    找不到時回傳 $null 並顯示警告
#>
function Get-WebAppObjectId {
    $clientId = [string]$settings['AZURE_CLIENT_ID']
    if ($settings.ContainsKey('AZURE_CLIENT_SECRET')) {
        Write-Warning '網站用服務主體的密碼（AZURE_CLIENT_SECRET）登入，不是受控識別。密碼會過期，建議改用受控識別。'
        if (-not $clientId) {
            return $null
        }
        $sp = Get-AzADServicePrincipal -ApplicationId $clientId
        if ($sp) {
            Write-Host "  網站使用服務主體：$($sp.DisplayName)"
            return $sp.Id
        }
        return $null
    }

    $identities = @(Get-WebAppIdentity)
    if ($identities.Count -eq 0) {
        Write-Warning '網站沒有受控識別，DefaultAzureCredential 無法存取 Key Vault。'
        return $null
    }

    if ($clientId) {
        $match = $identities | Where-Object { $_.ClientId -eq $clientId } | Select-Object -First 1
        if (-not $match) {
            Write-Warning "AZURE_CLIENT_ID（$clientId）不是網站上的任何使用者指派識別。"
            return $null
        }
        Write-Host "  網站使用 AZURE_CLIENT_ID 指定的識別：$($match.類型)"
        return $match.PrincipalId
    }

    $systemAssigned = $identities | Where-Object { $_.類型 -eq '系統指派' } | Select-Object -First 1
    if (-not $systemAssigned) {
        Write-Warning '網站只有使用者指派識別，但沒有設定 AZURE_CLIENT_ID，DefaultAzureCredential 不知道要用哪一個。'
        return $null
    }
    Write-Host '  網站使用系統指派識別。'
    return $systemAssigned.PrincipalId
}

<#
.SYNOPSIS
    角色指派的範圍改成好讀的名稱
#>
function Format-Scope {
    param([string] $Scope)
    if ($Scope -eq $vaultId) {
        return 'Key Vault'
    }
    if ($Scope.StartsWith("$vaultId/", [StringComparison]::OrdinalIgnoreCase)) {
        return $Scope.Substring($vaultId.Length + 1)
    }
    if ($Scope -match '^/subscriptions/[^/]+$') {
        return '訂閱'
    }
    if ($Scope -match '^/subscriptions/[^/]+/resourceGroups/([^/]+)$') {
        return "資源群組 $($Matches[1])"
    }
    if ($Scope -eq '/') {
        return '根管理群組'
    }
    return $Scope
}

<#
.SYNOPSIS
    Key Vault 上（含繼承與子範圍，例如單一 Key）的角色指派
#>
function Get-VaultRoleAssignment {
    return @(Get-AzRoleAssignment -Scope $vaultId)
}

<#
.SYNOPSIS
    某個 ObjectId 的角色名稱
#>
function Get-AssignedRole {
    param([object[]] $Assignments, [string] $ObjectId)
    return @($Assignments | Where-Object { $_.ObjectId -eq $ObjectId } | Select-Object -ExpandProperty RoleDefinitionName -Unique)
}

<#
.SYNOPSIS
    角色清單裡有沒有任一個需要的角色
#>
function Test-HasAnyRole {
    param([string[]] $Assigned, [string[]] $Required)
    return [bool]($Assigned | Where-Object { $Required -contains $_ })
}

<#
.SYNOPSIS
    讀取 RSA Key；不存在時回傳 $null（Get-AzKeyVaultKey 在 Key 不存在時會丟出 404）
#>
function Get-DataProtectionKey {
    try {
        return Get-AzKeyVaultKey -VaultName $KeyVaultName -Name $KeyName
    }
    catch {
        if ($_.Exception.Message -match 'KeyNotFound|404') {
            return $null
        }
        throw
    }
}

<#
.SYNOPSIS
    目前登入的使用者；讀不到時回傳 $null
#>
function Get-SignedInUser {
    try {
        return Get-AzADUser -SignedIn
    }
    catch {
        Write-Warning "讀不到你自己的帳號（$($_.Exception.Message)），略過你自己的角色檢查。"
        return $null
    }
}

# ---------------------------------------------------------------------------
# Check：只讀取
# ---------------------------------------------------------------------------

if ($Phase -eq 'Check') {
    # 檢查結束時列出要處理的事
    $todo = New-Object System.Collections.Generic.List[string]

    Write-Host '== Key Vault =='
    $permissionModel = '存取原則（Access Policy）'
    if ($isRbac) {
        $permissionModel = 'RBAC'
    }
    [pscustomobject]@{
        資源群組           = $vault.ResourceGroupName
        位置               = $vault.Location
        SKU                = $vault.Sku
        權限模式           = $permissionModel
        SoftDelete         = [bool]$vault.EnableSoftDelete
        SoftDelete保留天數 = $vault.SoftDeleteRetentionInDays
        PurgeProtection    = [bool]$vault.EnablePurgeProtection
        公用網路存取       = $vault.PublicNetworkAccess
        防火牆預設動作     = $vault.NetworkAcls.DefaultAction
    } | Format-List

    if (-not $isRbac) {
        Write-Warning '目前是存取原則模式。切換成 RBAC 前要先指派角色（網站讀設定的角色、你自己的管理角色），否則切換後網站會讀不到設定。'
        $todo.Add('先指派 RBAC 角色，再把 Key Vault 切換成 RBAC（Setup 不處理，請在 Portal 操作）')
    }
    if (-not $vault.EnableSoftDelete) {
        Write-Warning '沒有開啟 soft-delete：Key 被刪除後無法復原。'
        $todo.Add('開啟 soft-delete')
    }
    if (-not $vault.EnablePurgeProtection) {
        # 開啟後無法關閉：刪除的 Key、Secret 與 Key Vault 本身在保留天數內都不能被永久清除，也不能用同名重建
        Write-Warning '沒有開啟 purge protection：有權限的人可以永久清除 Key，所有 Data Protection 金鑰會無法解密（全站登出、表單失效）。開啟後無法關閉。'
        $todo.Add('開啟 purge protection（開啟後無法關閉）')
    }
    if ($vault.PublicNetworkAccess -eq 'Disabled' -or $vault.NetworkAcls.DefaultAction -eq 'Deny') {
        Write-Warning '有網路限制：從這台電腦可能讀不到 Key（下面的 RSA Key 檢查可能失敗），網站也要在允許的網路或 IP 清單內。'
    }

    Write-Host '== 存取原則（Access Policy）=='
    $policies = @($vault.AccessPolicies)
    if ($policies.Count -eq 0) {
        Write-Host '  沒有存取原則。'
    }
    else {
        $policies | Select-Object DisplayName, ObjectId,
            @{ Name = 'Keys'; Expression = { $_.PermissionsToKeys -join ',' } },
            @{ Name = 'Secrets'; Expression = { $_.PermissionsToSecrets -join ',' } },
            @{ Name = 'Certificates'; Expression = { $_.PermissionsToCertificates -join ',' } } |
            Format-List
        if ($isRbac) {
            Write-Warning "RBAC 模式下這 $($policies.Count) 筆存取原則不會生效，但有人把 Key Vault 切回存取原則模式時會立刻恢復。確認網站與你自己都有 RBAC 角色後，建議刪除。"
            $todo.Add("刪除殘留的 $($policies.Count) 筆存取原則")
        }
    }

    Write-Host '== 網站的身分 =='
    Get-WebAppIdentity | Format-Table -AutoSize
    $appObjectId = Get-WebAppObjectId
    if (-not $appObjectId) {
        $todo.Add('確認網站存取 Key Vault 的身分')
    }

    Write-Host '== 網站設定 =='
    $configuredVault = [string]$settings['KeyVaultName']
    Write-Host "  KeyVaultName：$configuredVault"
    if ($configuredVault -and $configuredVault -ne $KeyVaultName) {
        Write-Warning "網站讀的是另一個 Key Vault（$configuredVault），RSA Key 也建議建在那個 Key Vault。"
    }
    $currentKeyUri = [string]$settings[$keyUriSettingName]
    if ($currentKeyUri -eq $keyUri) {
        Write-Host "  $keyUriSettingName：$currentKeyUri"
    }
    elseif ($currentKeyUri) {
        Write-Warning "$keyUriSettingName 是 $currentKeyUri，和預期的 $keyUri 不同（Setup 會改成預期的值）。"
        $todo.Add("網站的設定 $keyUriSettingName 改成 $keyUri")
    }
    else {
        Write-Host "  $keyUriSettingName：未設定"
        $todo.Add("網站加上設定 $keyUriSettingName")
    }

    Write-Host '== Key Vault 的角色指派（含從資源群組、訂閱繼承的）=='
    $assignments = Get-VaultRoleAssignment
    $assignments |
        Sort-Object RoleDefinitionName, DisplayName |
        Select-Object DisplayName, ObjectId, ObjectType, RoleDefinitionName,
            @{ Name = '範圍'; Expression = { Format-Scope -Scope $_.Scope } } |
        Format-Table -AutoSize

    $unnamed = @($assignments | Where-Object { -not $_.DisplayName } | Select-Object -ExpandProperty ObjectId -Unique)
    foreach ($objectId in $unnamed) {
        Write-Warning "$objectId 沒有顯示名稱：可能已經刪除（例如刪掉的 Function App 或應用程式），或你沒有讀取目錄的權限。確認用不到後可以移除這個角色指派。"
    }

    if ($appObjectId) {
        $appRoles = Get-AssignedRole -Assignments $assignments -ObjectId $appObjectId
        Write-Host "  網站的角色：$(if ($appRoles.Count -eq 0) { '（沒有）' } else { $appRoles -join '、' })"
        if ($isRbac -and -not (Test-HasAnyRole -Assigned $appRoles -Required $secretReadRoles)) {
            Write-Warning '網站沒有讀取 Secret 的角色，但網站目前讀得到設定：可能是透過群組或其他方式授權，請在 Portal 確認。'
        }
        if (-not (Test-HasAnyRole -Assigned $appRoles -Required $keyWrapRoles)) {
            $todo.Add("網站指派 $keyWrapRole（範圍只限 Key $KeyName）")
        }
    }

    $me = Get-SignedInUser
    if ($me) {
        $myRoles = Get-AssignedRole -Assignments $assignments -ObjectId $me.Id
        Write-Host "  你的角色：$(if ($myRoles.Count -eq 0) { '（沒有直接指派）' } else { $myRoles -join '、' })"
        if ($isRbac -and -not (Test-HasAnyRole -Assigned $myRoles -Required $keyCreateRoles)) {
            # 透過群組取得的角色不會出現在這裡
            Write-Warning '你沒有直接指派的 Key Vault Crypto Officer 或 Administrator 角色，可能無法建立 Key（透過群組取得的角色不會列在這裡）。'
            $todo.Add('你自己指派 Key Vault Crypto Officer（建立 Key 用）')
        }
    }

    Write-Host "== RSA Key：$KeyName =="
    try {
        $key = Get-DataProtectionKey
        if ($key) {
            [pscustomobject]@{
                類型     = $key.Key.KeyType
                允許操作 = $key.Key.KeyOps -join ','
                啟用     = $key.Enabled
                建立時間 = $key.Created
                到期時間 = $key.Expires
                網址     = $keyUri
            } | Format-List
            if ($key.Expires) {
                Write-Warning 'Key 設定了到期時間：到期後無法再加密新的 Data Protection 金鑰。建議不要設定到期。'
            }
        }
        else {
            Write-Host '  還沒建立。'
            $todo.Add("建立 RSA Key：$KeyName")
        }
    }
    catch {
        Write-Warning "讀不到 Key：$($_.Exception.Message)"
        Write-Warning '可能是你的帳號沒有讀取 Key 的角色（例如 Key Vault Crypto Officer），或網路限制擋住了這台電腦。'
    }

    Write-Host '== 要處理的事 =='
    if ($todo.Count -eq 0) {
        Write-Host '  沒有。'
    }
    else {
        foreach ($item in $todo) {
            Write-Host "  - $item"
        }
    }
}

# ---------------------------------------------------------------------------
# Setup
# ---------------------------------------------------------------------------

if ($Phase -eq 'Setup') {
    if (-not $isRbac) {
        throw 'Key Vault 還是存取原則模式。請先在 Portal 指派 RBAC 角色並切換成 RBAC，再執行 Setup。'
    }

    $appObjectId = Get-WebAppObjectId
    if (-not $appObjectId) {
        throw '找不到網站存取 Key Vault 的身分（見上面的警告），先執行 -Phase Check 確認。'
    }

    Write-Host "== 1. 建立 RSA Key：$KeyName =="
    if (Get-DataProtectionKey) {
        Write-Host '  已經建立'
    }
    elseif ($PSCmdlet.ShouldProcess($KeyVaultName, "建立 RSA 2048 Key $KeyName（只允許 wrapKey、unwrapKey，不設到期）")) {
        # 只用來包 Data Protection 金鑰，其他操作都不允許
        Add-AzKeyVaultKey -VaultName $KeyVaultName -Name $KeyName -Destination Software -KeyType RSA -Size 2048 -KeyOps @('wrapKey', 'unwrapKey') | Out-Null
        Write-Host '  已建立'
    }

    Write-Host "== 2. 網站指派 $keyWrapRole（範圍只限這把 Key）=="
    $assignments = Get-VaultRoleAssignment
    $existing = $assignments | Where-Object {
        $_.ObjectId -eq $appObjectId -and $_.RoleDefinitionName -eq $keyWrapRole -and $_.Scope -eq $keyScope
    }
    if ($existing) {
        Write-Host '  已經指派'
    }
    elseif ($PSCmdlet.ShouldProcess($keyScope, "指派 $keyWrapRole 給網站（ObjectId $appObjectId）")) {
        New-AzRoleAssignment -ObjectId $appObjectId -RoleDefinitionName $keyWrapRole -Scope $keyScope | Out-Null
        Write-Host '  已指派（生效可能要等幾分鐘）'
    }

    Write-Host "== 3. 網站設定 $keyUriSettingName =="
    if ($settings[$keyUriSettingName] -eq $keyUri) {
        Write-Host '  已經設定過'
    }
    else {
        # Set-AzWebApp -AppSettings 會整批取代，所以在現有的設定上加這一筆。
        # 舊版程式不讀這個設定；新版程式部署後，第一次產生的 Data Protection 金鑰就會加密
        $settings[$keyUriSettingName] = $keyUri
        if ($PSCmdlet.ShouldProcess($WebAppName, "新增應用程式設定 $keyUriSettingName = $keyUri（網站會重新啟動）")) {
            Set-AzWebApp -ResourceGroupName $ResourceGroupName -Name $WebAppName -AppSettings $settings | Out-Null
            Write-Host '  已設定（網站會重新啟動）'
        }
    }

    Write-Host '== 4. 開啟 purge protection =='
    if ($vault.EnablePurgeProtection) {
        Write-Host '  已經開啟'
    }
    elseif ($WhatIfPreference) {
        Write-Host "What if: 在 Key Vault $KeyVaultName 開啟 purge protection（會再詢問一次）"
    }
    elseif ($PSCmdlet.ShouldContinue(
            "開啟後無法關閉。刪除的 Key、Secret 與 Key Vault 本身，在 $($vault.SoftDeleteRetentionInDays) 天內都不能被永久清除，Key Vault 名稱也不能重複使用。",
            "在 $KeyVaultName 開啟 purge protection？")) {
        Update-AzKeyVault -ResourceGroupName $vault.ResourceGroupName -VaultName $KeyVaultName -EnablePurgeProtection | Out-Null
        Write-Host '  已開啟'
    }
    else {
        Write-Host '  略過'
    }

    Write-Host '== 5. 刪除殘留的存取原則 =='
    $policies = @($vault.AccessPolicies)
    if ($policies.Count -eq 0) {
        Write-Host '  沒有存取原則'
    }
    else {
        # RBAC 模式下存取原則不會生效，刪除不影響目前的權限。
        # 保險起見，確認網站與你自己都有 RBAC 角色才刪，避免日後切回存取原則模式時沒有人能存取
        $appRoles = Get-AssignedRole -Assignments $assignments -ObjectId $appObjectId
        $me = Get-SignedInUser
        $myRoles = @()
        if ($me) {
            $myRoles = Get-AssignedRole -Assignments $assignments -ObjectId $me.Id
        }

        if (-not (Test-HasAnyRole -Assigned $appRoles -Required $secretReadRoles)) {
            Write-Warning '網站沒有讀取 Secret 的 RBAC 角色，不刪除存取原則。'
        }
        elseif (-not ($myRoles -contains 'Key Vault Administrator')) {
            Write-Warning '你沒有直接指派的 Key Vault Administrator 角色，不刪除存取原則。'
        }
        else {
            foreach ($policy in $policies) {
                $label = $policy.DisplayName
                if (-not $label) {
                    $label = $policy.ObjectId
                }
                if ($PSCmdlet.ShouldProcess($KeyVaultName, "刪除存取原則：$label")) {
                    Remove-AzKeyVaultAccessPolicy -ResourceGroupName $vault.ResourceGroupName -VaultName $KeyVaultName -ObjectId $policy.ObjectId | Out-Null
                    Write-Host "  已刪除：$label"
                }
            }
        }
    }

    Write-Host ''
    Write-Host '完成。角色指派生效可能要等 5～10 分鐘，之後再部署網站；部署後執行 -Phase Check 確認。'
}
