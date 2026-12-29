// 監控：Application Insights、可用性測試、Action Group 與警示規則。
// 警示的門檻與說明與 docs/azure-alerts.md、docs/azure-alerts.ps1 一致；改門檻時三處要一起改。

@description('資源所在區域')
param location string

@description('Application Insights 名稱')
param appInsightsName string

@description('Application Insights 連結的 Log Analytics workspace 資源 ID')
param logAnalyticsWorkspaceId string

@description('網站的公開網址，可用性測試會檢查這個網址')
param siteUrl string

@description('收警示的 Email（從環境變數帶入，不寫進 repo）')
param alertEmail string

resource appInsights 'microsoft.insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    Flow_Type: 'Redfield'
    IngestionMode: 'LogAnalytics'
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
    Request_Source: 'IbizaWebAppExtensionCreate'
    RetentionInDays: 90
    WorkspaceResourceId: logAnalyticsWorkspaceId
  }
}

// #1 的可用性測試：亞洲三個地點每 15 分鐘檢查首頁
// Standard test 依執行次數收費，五個地點每 5 分鐘一個月約 NT$830，是 Azure Monitor 最大的費用，
// 所以只留讀者所在的亞洲地點、拉長間隔（約 NT$165），網站掛掉最慢約 15 分鐘收到通知。
resource homeWebTest 'microsoft.insights/webtests@2022-06-15' = {
  name: 'involver-home'
  location: location
  tags: {
    'hidden-link:${appInsights.id}': 'Resource'
  }
  properties: {
    Enabled: true
    Frequency: 900
    Kind: 'standard'
    Locations: [
      { Id: 'apac-hk-hkn-azr' }
      { Id: 'apac-sg-sin-azr' }
      { Id: 'apac-jp-kaw-edge' }
    ]
    Name: 'involver-home'
    Request: {
      HttpVerb: 'GET'
      RequestUrl: siteUrl
    }
    RetryEnabled: true
    SyntheticMonitorId: 'involver-home'
    Timeout: 30
    ValidationRules: {
      ExpectedHttpStatusCode: 200
      SSLCertRemainingLifetimeCheck: 7
      SSLCheck: true
    }
  }
}

resource alertsActionGroup 'microsoft.insights/actionGroups@2023-01-01' = {
  name: 'involver-alerts'
  location: 'Global'
  properties: {
    azureAppPushReceivers: [
      {
        emailAddress: alertEmail
        name: 'push'
      }
    ]
    emailReceivers: [
      {
        emailAddress: alertEmail
        name: 'email'
        useCommonAlertSchema: true
      }
    ]
    enabled: true
    groupShortName: 'involver'
  }
}

// Application Insights 建立時自動產生的 Smart Detection 通知對象
resource smartDetectionActionGroup 'microsoft.insights/actionGroups@2023-01-01' = {
  name: 'Application Insights Smart Detection'
  location: 'Global'
  properties: {
    armRoleReceivers: [
      {
        name: 'Monitoring Contributor'
        roleId: '749f88d5-cbae-40b8-bcfc-e573ddc772fa'
        useCommonAlertSchema: true
      }
      {
        name: 'Monitoring Reader'
        roleId: '43d0d8ad-25c7-4714-9337-8ba259a9fe05'
        useCommonAlertSchema: true
      }
    ]
    enabled: true
    groupShortName: 'SmartDetect'
  }
}

resource failureAnomalies 'microsoft.alertsManagement/smartDetectorAlertRules@2021-04-01' = {
  name: 'Failure Anomalies - ${appInsightsName}'
  location: 'global'
  properties: {
    actionGroups: {
      groupIds: [
        smartDetectionActionGroup.id
      ]
    }
    description: 'Failure Anomalies notifies you of an unusual rise in the rate of failed HTTP requests or dependency calls.'
    detector: {
      id: 'FailureAnomaliesDetector'
    }
    frequency: 'PT1M'
    scope: [
      appInsights.id
    ]
    severity: 'Sev3'
    state: 'Enabled'
  }
}

resource availabilityAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'involver-availability'
  location: 'global'
  tags: {
    'hidden-link:${homeWebTest.id}': 'Resource'
    'hidden-link:${appInsights.id}': 'Resource'
  }
  properties: {
    actions: [
      {
        actionGroupId: alertsActionGroup.id
      }
    ]
    autoMitigate: true
    criteria: {
      componentId: appInsights.id
      failedLocationCount: 2
      'odata.type': 'Microsoft.Azure.Monitor.WebtestLocationAvailabilityCriteria'
      webTestId: homeWebTest.id
    }
    description: '#1 網站掛掉：2 個以上地點檢查首頁失敗'
    enabled: true
    evaluationFrequency: 'PT1M'
    scopes: [
      homeWebTest.id
      appInsights.id
    ]
    severity: 1
    // 期間要涵蓋一次完整的測試間隔（15 分鐘），否則有些期間沒有資料、無法判斷失敗
    windowSize: 'PT15M'
  }
}

// ---- Log 警示（#2～#12）----
// 查詢字串照 Azure 上的內容保留 \r\n，避免 what-if 把換行差異當成變更。

resource involver_5xx 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-5xx'
  location: location
  properties: {
    displayName: 'involver-5xx'
    description: '#2 15 分鐘內 5 次以上 5xx'
    severity: 1
    enabled: true
    // Log 警示每 5 分鐘執行的費用是每 15 分鐘的 3 倍，網站規模還小，15 分鐘內通知就夠
    evaluationFrequency: 'PT15M'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: 'requests\r\n| where cloud_RoleName == "involver-docker"\r\n| where toint(resultCode) >= 500'
          timeAggregation: 'Count'
          operator: 'GreaterThanOrEqual'
          threshold: 5
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: true
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_daily_heartbeat 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-daily-heartbeat'
  location: location
  properties: {
    displayName: 'involver-daily-heartbeat'
    description: '#7 26 小時內每日排程沒有成功執行'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT1H'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT1H'
    overrideQueryTimeRange: 'P2D'
    criteria: {
      allOf: [
        {
          query: 'requests\r\n| where timestamp > ago(26h)\r\n| where cloud_RoleName == "involverroutinework"\r\n| where name == "InvolverDailyWork"\r\n| where success == true'
          timeAggregation: 'Count'
          operator: 'LessThan'
          threshold: 1
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'P1D'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_email_failure 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-email-failure'
  location: location
  properties: {
    displayName: 'involver-email-failure'
    description: '#3 寄信失敗（EventId 1001）'
    severity: 1
    enabled: true
    evaluationFrequency: 'PT15M'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: 'union traces, exceptions\r\n| where cloud_RoleName == "involver-docker"\r\n| where tostring(customDimensions.EventId) == "1001"'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'PT1H'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_login_failure_spike 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-login-failure-spike'
  location: location
  properties: {
    displayName: 'involver-login-failure-spike'
    description: '#11 15 分鐘內登入失敗 30 次以上'
    severity: 3
    enabled: true
    evaluationFrequency: 'PT15M'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: 'traces\r\n| where cloud_RoleName == "involver-docker"\r\n| where tostring(customDimensions.EventId) in ("1230", "1231")'
          timeAggregation: 'Count'
          operator: 'GreaterThanOrEqual'
          threshold: 30
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'PT1H'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_recommendation_failure 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-recommendation-failure'
  location: location
  properties: {
    displayName: 'involver-recommendation-failure'
    description: '#6 推薦排程失敗（每小時執行，抑制 6 小時）'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT1H'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT1H'
    criteria: {
      allOf: [
        {
          query: 'requests\r\n| where cloud_RoleName == "involverroutinework"\r\n| where name == "InvolverRecommendationWork"\r\n| where success == false'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'PT6H'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_recommendation_heartbeat 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-recommendation-heartbeat'
  location: location
  properties: {
    displayName: 'involver-recommendation-heartbeat'
    description: '#8 3 小時內推薦排程沒有成功執行'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT1H'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT3H'
    criteria: {
      allOf: [
        {
          query: 'requests\r\n| where cloud_RoleName == "involverroutinework"\r\n| where name == "InvolverRecommendationWork"\r\n| where success == true'
          timeAggregation: 'Count'
          operator: 'LessThan'
          threshold: 1
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'PT6H'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_routine_failure 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-routine-failure'
  location: location
  properties: {
    displayName: 'involver-routine-failure'
    description: '#5 每日、每週、每月排程失敗'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT1H'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT1H'
    criteria: {
      allOf: [
        {
          query: 'requests\r\n| where cloud_RoleName == "involverroutinework"\r\n| where name in ("InvolverDailyWork", "InvolverWeeklyWork", "InvolverMonthlyWork")\r\n| where success == false'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: true
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_security_spike 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-security-spike'
  location: location
  properties: {
    displayName: 'involver-security-spike'
    description: '#12 15 分鐘內安全性事件 50 次以上（機器人）'
    severity: 3
    enabled: true
    evaluationFrequency: 'PT15M'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: 'union traces, exceptions\r\n| where cloud_RoleName == "involver-docker"\r\n| where toint(customDimensions.EventId) between (1201 .. 1220)'
          timeAggregation: 'Count'
          operator: 'GreaterThanOrEqual'
          threshold: 50
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'PT1H'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_slow_response 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-slow-response'
  location: location
  properties: {
    displayName: 'involver-slow-response'
    description: '#10 P95 回應時間超過 3 秒'
    severity: 3
    enabled: true
    evaluationFrequency: 'PT15M'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: 'requests\r\n| where cloud_RoleName == "involver-docker"\r\n| summarize P95 = percentile(duration, 95)'
          timeAggregation: 'Maximum'
          metricMeasureColumn: 'P95'
          operator: 'GreaterThan'
          threshold: 3000
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'PT1H'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_sql_failure 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-sql-failure'
  location: location
  properties: {
    displayName: 'involver-sql-failure'
    description: '#4 資料庫連線失敗或逾時（不含讀者離開、請求 499 時被取消的查詢）'
    severity: 1
    enabled: true
    evaluationFrequency: 'PT15M'
    scopes: [
      appInsights.id
    ]
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: 'dependencies\r\n| where cloud_RoleName == "involver-docker"\r\n| where type == "SQL"\r\n| where success == false\r\n| join kind=leftanti (\r\n    requests\r\n    | where cloud_RoleName == "involver-docker"\r\n    | where resultCode == "499"\r\n    | project operation_Id\r\n) on operation_Id'
          timeAggregation: 'Count'
          operator: 'GreaterThanOrEqual'
          threshold: 3
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    muteActionsDuration: 'PT30M'
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}

resource involver_unconfirmed_ratio 'microsoft.insights/scheduledQueryRules@2023-12-01' = {
  name: 'involver-unconfirmed-ratio'
  location: location
  properties: {
    displayName: 'involver-unconfirmed-ratio'
    description: '#9 註冊後未驗證比例偏高（每日排程寫的 Warning）'
    severity: 2
    enabled: true
    evaluationFrequency: 'P1D'
    scopes: [
      appInsights.id
    ]
    windowSize: 'P1D'
    criteria: {
      allOf: [
        {
          query: 'traces\r\n| where cloud_RoleName == "involverroutinework"\r\n| where message has "have not confirmed their email"'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: false
    actions: {
      actionGroups: [
        alertsActionGroup.id
      ]
    }
  }
}


@description('Application Insights 資源 ID')
output appInsightsId string = appInsights.id

@description('收警示通知的 Action Group 資源 ID')
output alertsActionGroupId string = alertsActionGroup.id
