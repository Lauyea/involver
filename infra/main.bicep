// Involver 正式環境的基礎設施（資源群組 Involver）。
// 目前只用來跑 what-if，比對 Azure 現況與這份宣告；還沒有用它部署。用法見 infra/README.md。
targetScope = 'resourceGroup'

@description('正式環境各資源的名稱')
type resourceNames = {
  appInsights: string
  customDomainCertificate: string
  redirectDomainCertificate: string
  database: string
  dataProtectionKey: string
  functionApp: string
  functionContentShare: string
  functionPlan: string
  functionStorage: string
  keyVault: string
  mediaStorage: string
  registry: string
  sqlServer: string
  webApp: string
  webPlan: string
}

@description('資源所在區域')
param location string = resourceGroup().location

@description('網站的自訂網域')
param customDomain string

@description('轉址到自訂網域的網域')
param redirectDomain string

@description('收警示的 Email')
param alertEmail string

@description('GitHub Actions 部署用服務主體的 object ID')
param deployPrincipalId string

@description('網站系統指派受控識別的 principal ID')
param webAppPrincipalId string

@description('Application Insights 的 instrumentation key')
param appInsightsInstrumentationKey string

@description('Application Insights 連結的 Log Analytics workspace 資源 ID')
param logAnalyticsWorkspaceId string

@description('資源名稱')
param names resourceNames

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  params: {
    alertEmail: alertEmail
    appInsightsName: names.appInsights
    location: location
    logAnalyticsWorkspaceId: logAnalyticsWorkspaceId
    siteUrl: 'https://${customDomain}/'
  }
}

module web 'modules/web.bicep' = {
  name: 'web'
  params: {
    appInsightsId: monitoring.outputs.appInsightsId
    appInsightsInstrumentationKey: appInsightsInstrumentationKey
    customDomain: customDomain
    customDomainCertificateName: names.customDomainCertificate
    functionAppName: names.functionApp
    functionPlanName: names.functionPlan
    location: location
    redirectDomain: redirectDomain
    redirectDomainCertificateName: names.redirectDomainCertificate
    webAppName: names.webApp
    webPlanName: names.webPlan
  }
}

module data 'modules/data.bicep' = {
  name: 'data'
  params: {
    databaseName: names.database
    functionContentShareName: names.functionContentShare
    functionStorageName: names.functionStorage
    location: location
    mediaStorageName: names.mediaStorage
    sqlServerName: names.sqlServer
  }
}

module security 'modules/security.bicep' = {
  name: 'security'
  dependsOn: [
    web
  ]
  params: {
    dataProtectionKeyName: names.dataProtectionKey
    deployPrincipalId: deployPrincipalId
    functionAppName: names.functionApp
    keyVaultName: names.keyVault
    location: location
    registryName: names.registry
    sqlServerName: names.sqlServer
    webAppName: names.webApp
    webAppPrincipalId: webAppPrincipalId
  }
}

module resourceAlerts 'modules/resource-alerts.bicep' = {
  name: 'resource-alerts'
  params: {
    actionGroupId: monitoring.outputs.alertsActionGroupId
    databaseId: data.outputs.databaseId
    webPlanId: web.outputs.webPlanId
  }
}
