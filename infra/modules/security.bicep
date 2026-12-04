// 安全：Key Vault、Data Protection 金鑰、Container Registry、受控識別與角色指派。
// 不管理的項目：Key Vault 裡的秘密值、使用者本人的角色指派。
// Data Protection 的設定流程見 docs/azure-dataprotection.md。

@description('資源所在區域')
param location string

@description('Key Vault 名稱')
param keyVaultName string

@description('Data Protection 用的 RSA Key 名稱')
param dataProtectionKeyName string

@description('Container Registry 名稱')
param registryName string

@description('使用者指派受控識別名稱')
param userAssignedIdentityName string

@description('網站名稱')
param webAppName string

@description('排程 Function App 名稱')
param functionAppName string

@description('SQL Server 名稱')
param sqlServerName string

// principal ID 由參數帶入，不用 reference()：what-if 無法解析 reference()，會把每筆角色指派都列成變更。
@description('網站系統指派受控識別的 principal ID（從環境變數帶入）')
param webAppPrincipalId string

@description('使用者指派受控識別的 principal ID（從環境變數帶入）')
param userAssignedIdentityPrincipalId string

@description('GitHub Actions 部署用服務主體的 object ID（從環境變數帶入）')
param deployPrincipalId string

// 內建角色的定義 ID
var roles = {
  acrPull: '7f951dda-4ed3-4680-a7ca-43fe172d538d'
  acrPush: '8311e382-0749-4cb8-b61a-304f252e45ec'
  keyVaultCertificateUser: 'db79e9a7-68ee-4b58-9aeb-b90e7c24fcba'
  keyVaultCryptoServiceEncryptionUser: 'e147488a-f6f5-4113-8e2d-b22465e65bf6'
  keyVaultSecretsUser: '4633458b-17de-408a-b874-0445c86b69e6'
  sqlServerContributor: '6d8ee4ec-f05a-4a1d-8b00-a9b17e38b437'
  websiteContributor: 'de139f84-1756-47ae-9be6-808fbbe84772'
}

resource keyVault 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: keyVaultName
  location: location
  properties: {
    accessPolicies: []
    enabledForDeployment: false
    enabledForDiskEncryption: false
    enabledForTemplateDeployment: false
    enablePurgeProtection: true
    enableRbacAuthorization: true
    enableSoftDelete: true
    publicNetworkAccess: 'Enabled'
    sku: {
      family: 'A'
      name: 'standard'
    }
    softDeleteRetentionInDays: 90
    tenantId: subscription().tenantId
  }
}

// 加密 Data Protection 金鑰環用，只允許 wrap／unwrap
resource dataProtectionKey 'Microsoft.KeyVault/vaults/keys@2024-11-01' = {
  parent: keyVault
  name: dataProtectionKeyName
  properties: {
    attributes: {
      enabled: true
      exportable: false
    }
    keyOps: [
      'wrapKey'
      'unwrapKey'
    ]
    keySize: 2048
    kty: 'RSA'
    rotationPolicy: {
      lifetimeActions: [
        {
          action: {
            type: 'notify'
          }
          trigger: {
            timeBeforeExpiry: 'P30D'
          }
        }
      ]
    }
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2025-04-01' = {
  name: registryName
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: true
    anonymousPullEnabled: false
    dataEndpointEnabled: false
    encryption: {
      status: 'disabled'
    }
    networkRuleBypassOptions: 'AzureServices'
    policies: {
      azureADAuthenticationAsArmPolicy: {
        status: 'enabled'
      }
    }
    publicNetworkAccess: 'Enabled'
    zoneRedundancy: 'Disabled'
  }
}

resource userAssignedIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: userAssignedIdentityName
  location: location
}

resource webApp 'Microsoft.Web/sites@2024-11-01' existing = {
  name: webAppName
}

resource functionApp 'Microsoft.Web/sites@2024-11-01' existing = {
  name: functionAppName
}

resource sqlServer 'Microsoft.Sql/servers@2023-08-01' existing = {
  name: sqlServerName
}

// ---- 角色指派 ----
// 名稱沿用 Azure 上現有的 GUID，what-if 才會比對到同一筆指派而不是新增。

// 網站：讀 Key Vault 的秘密與憑證
resource webSecretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: '3fc8dc7a-5186-44b5-b858-8d095b41555e'
  properties: {
    principalId: webAppPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.keyVaultSecretsUser)
  }
}

resource webCertificateUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: 'cec4075c-196c-42f3-a962-6ed8b8f76682'
  properties: {
    principalId: webAppPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.keyVaultCertificateUser)
  }
}

// 網站：用 Data Protection 金鑰 wrap／unwrap（範圍只到這把金鑰）
resource webCryptoUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: dataProtectionKey
  name: '89ec5329-8dee-460d-a2ae-cac3d47acd02'
  properties: {
    principalId: webAppPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.keyVaultCryptoServiceEncryptionUser)
  }
}

resource identityAcrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: registry
  name: '4a0b9aa9-f65f-5692-90da-e0dbb190b888'
  properties: {
    principalId: userAssignedIdentityPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.acrPull)
  }
}

// GitHub Actions：推映像、部署網站與 Functions、執行 migration、讀秘密
resource deployAcrPush 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: registry
  name: 'f2eacbe3-1c17-42f0-996c-e1e25e9dba35'
  properties: {
    principalId: deployPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.acrPush)
  }
}

resource deployWebContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: webApp
  name: 'a2418e88-aae8-4b9e-8cb8-cc81d50099ba'
  properties: {
    principalId: deployPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.websiteContributor)
  }
}

resource deployFunctionContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: functionApp
  name: '6695ef57-5025-43b5-b22b-b35d232497a7'
  properties: {
    principalId: deployPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.websiteContributor)
  }
}

resource deploySqlContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: sqlServer
  name: '37e289b8-422f-4552-9d8b-33d561246ef4'
  properties: {
    principalId: deployPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.sqlServerContributor)
  }
}

resource deploySecretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: '84dc7709-8a88-4473-a8fe-53a5e64d5c9a'
  properties: {
    principalId: deployPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.keyVaultSecretsUser)
  }
}
