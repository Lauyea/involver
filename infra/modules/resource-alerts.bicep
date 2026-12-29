// 資料庫與 App Service 方案的資源用量警示（metric 警示，#14～#17）。
// 和 monitoring.bicep 分開，因為要等資料庫與方案都宣告了才能建立。
// 門檻與說明與 docs/azure-alerts.md、docs/azure-alerts.ps1 一致；改門檻時三處要一起改。

@description('收通知的 Action Group 資源 ID')
param actionGroupId string

@description('資料庫的資源 ID')
param databaseId string

@description('網站的 App Service 方案資源 ID')
param webPlanId string

@description('一條資源用量警示：指標超過門檻（百分比）時通知')
type usageAlert = {
  name: string
  description: string
  severity: 1 | 2 | 3
  scope: string
  metricNamespace: string
  metricName: string
  timeAggregation: 'Average' | 'Maximum'
  threshold: int
  evaluationFrequency: string
  windowSize: string
}

var alerts usageAlert[] = [
  {
    name: 'involver-db-storage'
    description: '#14 資料庫容量超過上限的 60%'
    severity: 2
    scope: databaseId
    metricNamespace: 'Microsoft.Sql/servers/databases'
    metricName: 'storage_percent'
    timeAggregation: 'Maximum'
    threshold: 60
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
  }
  {
    // 警示觸發後要等解除才會再通知，所以快滿時另外用一條提醒
    name: 'involver-db-storage-critical'
    description: '#15 資料庫容量超過上限的 85%，滿了就不能寫入'
    severity: 1
    scope: databaseId
    metricNamespace: 'Microsoft.Sql/servers/databases'
    metricName: 'storage_percent'
    timeAggregation: 'Maximum'
    threshold: 85
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
  }
  {
    name: 'involver-db-dtu'
    description: '#16 資料庫 DTU 的 15 分鐘平均超過 80%'
    severity: 2
    scope: databaseId
    metricNamespace: 'Microsoft.Sql/servers/databases'
    metricName: 'dtu_consumption_percent'
    timeAggregation: 'Average'
    threshold: 80
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
  }
  {
    // 平時就在 77% 左右，偶爾短暫到 100%，所以看 15 分鐘平均
    name: 'involver-plan-memory'
    description: '#17 App Service 方案記憶體的 15 分鐘平均超過 90%'
    severity: 2
    scope: webPlanId
    metricNamespace: 'Microsoft.Web/serverfarms'
    metricName: 'MemoryPercentage'
    timeAggregation: 'Average'
    threshold: 90
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
  }
]

resource usageAlerts 'Microsoft.Insights/metricAlerts@2018-03-01' = [
  for alert in alerts: {
    name: alert.name
    location: 'global'
    properties: {
      actions: [
        {
          actionGroupId: actionGroupId
        }
      ]
      autoMitigate: true
      criteria: {
        allOf: [
          {
            criterionType: 'StaticThresholdCriterion'
            metricName: alert.metricName
            metricNamespace: alert.metricNamespace
            // docs/azure-alerts.ps1 的 cmdlet 固定用這個名稱
            name: 'metric1'
            operator: 'GreaterThan'
            skipMetricValidation: false
            threshold: alert.threshold
            timeAggregation: alert.timeAggregation
          }
        ]
        'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      }
      description: alert.description
      enabled: true
      evaluationFrequency: alert.evaluationFrequency
      scopes: [
        alert.scope
      ]
      severity: alert.severity
      windowSize: alert.windowSize
    }
  }
]
