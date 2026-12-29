// 資料：Azure SQL 與 Storage。
// 不管理的項目：SQL 管理員帳號密碼、開發者自己加的連線 IP 防火牆規則（ClientIPAddress_*）、
// Functions 自動建立的診斷資料表。

@description('資源所在區域')
param location string

@description('SQL Server 名稱')
param sqlServerName string

@description('資料庫名稱')
param databaseName string

@description('存放上傳圖片與影片的 Storage 帳戶名稱')
param mediaStorageName string

@description('排程 Function App 使用的 Storage 帳戶名稱')
param functionStorageName string

@description('排程 Function App 的檔案共用名稱')
param functionContentShareName string

@description('對外公開讀取的 blob 容器')
param mediaContainers array = [
  'article'
  'baptismbyfire'
  'dysonpunk'
  'penacony'
  'video'
]

resource sqlServer 'Microsoft.Sql/servers@2023-08-01' = {
  name: sqlServerName
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    restrictOutboundNetworkAccess: 'Disabled'
    version: '12.0'
  }
}

// 允許 Azure 服務（網站、Functions、GitHub Actions 的 migration）連線
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01' = {
  parent: sqlServer
  name: 'AllowAllWindowsAzureIps'
  properties: {
    endIpAddress: '0.0.0.0'
    startIpAddress: '0.0.0.0'
  }
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: sqlServer
  name: databaseName
  location: location
  sku: {
    capacity: 10
    name: 'Standard'
    tier: 'Standard'
  }
  properties: {
    catalogCollation: 'SQL_Latin1_General_CP1_CI_AS'
    collation: 'Chinese_Taiwan_Stroke_CS_AS'
    maxSizeBytes: 524288000
    readScale: 'Disabled'
    requestedBackupStorageRedundancy: 'Geo'
    zoneRedundant: false
  }
}

resource shortTermBackup 'Microsoft.Sql/servers/databases/backupShortTermRetentionPolicies@2023-08-01' = {
  parent: database
  name: 'default'
  properties: {
    diffBackupIntervalInHours: 24
    retentionDays: 7
  }
}

resource transparentDataEncryption 'Microsoft.Sql/servers/databases/transparentDataEncryption@2023-08-01' = {
  parent: database
  name: 'current'
  properties: {
    state: 'Enabled'
  }
}

resource mediaStorage 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: mediaStorageName
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_RAGRS'
  }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: true
    allowCrossTenantReplication: true
    allowSharedKeyAccess: true
    defaultToOAuthAuthentication: false
    dnsEndpointType: 'Standard'
    minimumTlsVersion: 'TLS1_2'
    networkAcls: {
      bypass: 'AzureServices'
      defaultAction: 'Allow'
    }
    publicNetworkAccess: 'Enabled'
    supportsHttpsTrafficOnly: true
  }
}

resource mediaBlobService 'Microsoft.Storage/storageAccounts/blobServices@2024-01-01' = {
  parent: mediaStorage
  name: 'default'
  properties: {
    changeFeed: {
      enabled: false
    }
    containerDeleteRetentionPolicy: {
      days: 7
      enabled: true
    }
    deleteRetentionPolicy: {
      allowPermanentDelete: false
      days: 7
      enabled: true
    }
    isVersioningEnabled: false
    restorePolicy: {
      enabled: false
    }
  }
}

resource mediaContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2024-01-01' = [
  for name in mediaContainers: {
    parent: mediaBlobService
    name: name
    properties: {
      defaultEncryptionScope: '$account-encryption-key'
      denyEncryptionScopeOverride: false
      publicAccess: 'Blob'
    }
  }
]

resource functionStorage 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: functionStorageName
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: true
    minimumTlsVersion: 'TLS1_2'
    networkAcls: {
      bypass: 'None'
      defaultAction: 'Allow'
    }
    supportsHttpsTrafficOnly: true
  }
}

resource functionBlobService 'Microsoft.Storage/storageAccounts/blobServices@2024-01-01' = {
  parent: functionStorage
  name: 'default'
  properties: {
    deleteRetentionPolicy: {
      allowPermanentDelete: false
      days: 7
      enabled: true
    }
  }
}

resource functionFileService 'Microsoft.Storage/storageAccounts/fileServices@2024-01-01' = {
  parent: functionStorage
  name: 'default'
}

resource functionContentShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2024-01-01' = {
  parent: functionFileService
  name: functionContentShareName
  properties: {
    accessTier: 'TransactionOptimized'
    enabledProtocols: 'SMB'
    shareQuota: 102400
  }
}

@description('資料庫的資源 ID')
output databaseId string = database.id
