// 正式環境的參數。個人資料與帳號 ID 不放進 repo，由 infra/whatif.ps1 從 Azure 查出後用環境變數帶入。
// 環境變數沒有預設值：少設一個就編譯失敗，避免帶著空字串部署。
using 'main.bicep'

param customDomain = 'involver.tw'

param alertEmail = readEnvironmentVariable('INVOLVER_ALERT_EMAIL')

param deployPrincipalId = readEnvironmentVariable('INVOLVER_DEPLOY_PRINCIPAL_ID')

param webAppPrincipalId = readEnvironmentVariable('INVOLVER_WEB_PRINCIPAL_ID')

param userAssignedIdentityPrincipalId = readEnvironmentVariable('INVOLVER_UAI_PRINCIPAL_ID')

param appInsightsInstrumentationKey = readEnvironmentVariable('INVOLVER_APPINSIGHTS_KEY')

param logAnalyticsWorkspaceId = readEnvironmentVariable('INVOLVER_LOG_WORKSPACE_ID')

param names = {
  appInsights: 'involver-docker'
  customDomainCertificate: 'involver.tw-involver-docker'
  database: 'Involver'
  dataProtectionKey: 'dataprotection'
  functionApp: 'InvolverRoutineWork'
  functionContentShare: 'involverroutinework9508'
  functionPlan: 'ASP-Involver-91a6'
  functionStorage: 'storageaccountinvolb0e5'
  keyVault: 'InvolverKeys'
  mediaStorage: 'involverblob'
  registry: 'involver'
  sqlServer: 'involversqlserver'
  userAssignedIdentity: 'ua-id-a52c'
  webApp: 'involver-docker'
  webPlan: 'ASP-Involver-ac39'
}
