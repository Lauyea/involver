// 網站（Linux 容器）與排程（Azure Functions）的 App Service。
// 不管理的項目：容器映像標籤（每次部署由 GitHub Actions 更新）、App Settings 與連線字串（含秘密），
// 以及 Functions 的函式本身（由程式碼部署）。

@description('資源所在區域')
param location string

@description('網站名稱')
param webAppName string

@description('網站的 App Service 方案名稱')
param webPlanName string

@description('排程 Function App 名稱')
param functionAppName string

@description('排程 Function App 的方案名稱（Consumption）')
param functionPlanName string

@description('自訂網域')
param customDomain string

@description('自訂網域使用的 App Service 受控憑證名稱')
param customDomainCertificateName string

@description('轉址到自訂網域的網域（www），由網站的轉址規則導到 customDomain')
param redirectDomain string

@description('轉址網域使用的 App Service 受控憑證名稱')
param redirectDomainCertificateName string

@description('Application Insights 資源 ID，用於 Portal 的連結標籤')
param appInsightsId string

@description('Application Insights 的 instrumentation key，Function App 的舊版連結標籤用（從環境變數帶入）')
param appInsightsInstrumentationKey string

resource webPlan 'Microsoft.Web/serverfarms@2024-11-01' = {
  name: webPlanName
  location: location
  kind: 'linux'
  sku: {
    capacity: 1
    family: 'B'
    name: 'B1'
    size: 'B1'
    tier: 'Basic'
  }
  properties: {
    reserved: true
    zoneRedundant: false
  }
}

resource functionPlan 'Microsoft.Web/serverfarms@2024-11-01' = {
  name: functionPlanName
  location: location
  kind: 'functionapp'
  sku: {
    family: 'Y'
    name: 'Y1'
    size: 'Y1'
    tier: 'Dynamic'
  }
  properties: {
    reserved: false
  }
}

resource webApp 'Microsoft.Web/sites@2024-11-01' = {
  name: webAppName
  location: location
  kind: 'app,linux,container'
  tags: {
    'hidden-link: /app-insights-resource-id': appInsightsId
  }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    clientAffinityEnabled: false
    clientCertEnabled: false
    clientCertMode: 'Required'
    enabled: true
    httpsOnly: true
    keyVaultReferenceIdentity: 'SystemAssigned'
    publicNetworkAccess: 'Enabled'
    reserved: true
    serverFarmId: webPlan.id
  }
}

// 網站設定寫在 sites/config，不寫在 sites 的 siteConfig（what-if 會替 siteConfig 補預設值，產生雜訊）
resource webAppConfig 'Microsoft.Web/sites/config@2024-11-01' = {
  parent: webApp
  name: 'web'
  properties: {
    acrUseManagedIdentityCreds: false
    alwaysOn: false
    ftpsState: 'FtpsOnly'
    // 瀏覽器到 App Service 前端改用 HTTP/2：同一條連線並行下載 CSS、JS（PageSpeed「新式 HTTP」）。前端到容器仍是 HTTP/1.1
    http20Enabled: true
    minTlsVersion: '1.2'
    scmMinTlsVersion: '1.2'
    // Linux 只認得 IANA 名稱；寫成 Windows 的 Taipei Standard Time 不會報錯，但網站會跑在 UTC。
    // 應用程式設定 WEBSITE_TIME_ZONE 會蓋過這個值，要連同 TZ 一起改（見 infra/README.md「時區」）
    websiteTimeZone: 'Asia/Taipei'
  }
}

// 關閉 FTP 與 SCM 的基本驗證，部署一律用 GitHub Actions 的 OIDC
resource webAppFtpPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  parent: webApp
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource webAppScmPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  parent: webApp
  name: 'scm'
  properties: {
    allow: false
  }
}

// 受控憑證會自動續約，指紋從憑證資源讀取，不寫死
resource customDomainCertificate 'Microsoft.Web/certificates@2024-11-01' existing = {
  name: customDomainCertificateName
}

resource customDomainBinding 'Microsoft.Web/sites/hostNameBindings@2024-11-01' = {
  parent: webApp
  name: customDomain
  properties: {
    hostNameType: 'Verified'
    siteName: webApp.name
    sslState: 'SniEnabled'
    thumbprint: customDomainCertificate.properties.thumbprint
  }
}

// www 也要 SSL 繫結：瀏覽器先完成 TLS 交握，網站才有機會回 301，沒有憑證會先出現憑證錯誤
resource redirectDomainCertificate 'Microsoft.Web/certificates@2024-11-01' existing = {
  name: redirectDomainCertificateName
}

resource redirectDomainBinding 'Microsoft.Web/sites/hostNameBindings@2024-11-01' = {
  parent: webApp
  name: redirectDomain
  properties: {
    hostNameType: 'Verified'
    siteName: webApp.name
    sslState: 'SniEnabled'
    thumbprint: redirectDomainCertificate.properties.thumbprint
  }
}

resource functionApp 'Microsoft.Web/sites@2024-11-01' = {
  name: functionAppName
  location: location
  kind: 'functionapp'
  tags: {
    'hidden-link: /app-insights-instrumentation-key': appInsightsInstrumentationKey
    'hidden-link: /app-insights-resource-id': appInsightsId
  }
  properties: {
    clientAffinityEnabled: false
    clientCertEnabled: false
    clientCertMode: 'Required'
    enabled: true
    httpsOnly: true
    keyVaultReferenceIdentity: 'SystemAssigned'
    publicNetworkAccess: 'Enabled'
    reserved: false
    serverFarmId: functionPlan.id
  }
}

resource functionAppConfig 'Microsoft.Web/sites/config@2024-11-01' = {
  parent: functionApp
  name: 'web'
  properties: {
    alwaysOn: false
    cors: {
      allowedOrigins: [
        'https://functions.azure.com'
        'https://functions-staging.azure.com'
        'https://functions-next.azure.com'
      ]
      supportCredentials: false
    }
    ftpsState: 'FtpsOnly'
    http20Enabled: false
    minTlsVersion: '1.2'
    netFrameworkVersion: 'v10.0'
    scmMinTlsVersion: '1.2'
    // Functions 是 Windows，用 Windows 的時區名稱
    websiteTimeZone: 'Taipei Standard Time'
  }
}

// 和網站一樣關閉基本驗證，Functions 也由 GitHub Actions 用 OIDC 部署
resource functionAppFtpPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  parent: functionApp
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource functionAppScmPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  parent: functionApp
  name: 'scm'
  properties: {
    allow: false
  }
}

@description('網站的 App Service 方案資源 ID')
output webPlanId string = webPlan.id
