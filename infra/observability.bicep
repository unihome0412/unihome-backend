// Observabilidad de UniHome: Action Group, alertas de plataforma y alertas
// de Application Insights/Log Analytics. Archivo separado de main.bicep para
// poder revisarlo y desplegarlo de forma independiente, sin re-evaluar ACR,
// Container App, identidades ni secretos.
//
// NO se despliega desde este repositorio todavía. El runbook de la sesión B
// exige aprobación humana y parámetros externos (correo del Action Group).
// Las alertas usan el workspace existente `log-unihome-dev` y la Container App
// existente `unihome-api`; no crean recursos de aplicación.

targetScope = 'resourceGroup'

@description('Región del workspace y de las alertas de Log Analytics. Real: eastus.')
param location string = 'eastus'

@description('Nombre de la Container App existente cuyo id se usa como scope de métricas.')
param containerAppName string = 'unihome-api'

@description('Nombre del Log Analytics workspace existente, workspace-based para Application Insights.')
param logAnalyticsWorkspaceName string = 'log-unihome-dev'

@description('Nombre del Action Group que se creará. No debe existir ya con otro propósito.')
param actionGroupName string = 'ag-unihome-dev'

@description('Correo del responsable que recibirá las alertas. Parámetro externo; no vive en el repositorio.')
param alertEmail string

@description('Réplicas esperadas para la alerta de capacidad. 1 antes de H; 2 después de habilitar la segunda réplica.')
@minValue(1)
param expectedReplicas int = 1

@description('Umbral de CPU por réplica en nanoCores. 200000000 = 80% de 0.25 vCPU.')
@minValue(1)
param cpuThresholdNanoCores int = 200000000

@description('Umbral de memoria por réplica en bytes. 450000000 = ~84% de 0.5 GiB.')
@minValue(1)
param memoryThresholdBytes int = 450000000

@description('Reinicios tolerados en 15 minutos antes de alertar. 0 alerta ante el primer reinicio.')
@minValue(0)
param restartThreshold int = 0

@description('Solicitudes 5xx toleradas en 5 minutos antes de alertar.')
@minValue(1)
param http5xxThreshold int = 5

@description('Percentil 95 de latencia (ms) tolerado antes de alertar.')
@minValue(1)
param latencyThresholdMs int = 2000

@description('Fallos de dependencia tolerados en 5 minutos antes de alertar.')
@minValue(1)
param dependencyFailureThreshold int = 5

resource containerApp 'Microsoft.App/containerApps@2024-03-01' existing = {
  name: containerAppName
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = {
  name: logAnalyticsWorkspaceName
}

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: actionGroupName
  location: 'global'
  properties: {
    groupShortName: 'unihome'
    enabled: true
    emailReceivers: [
      {
        name: 'responsable'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

resource cpuAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-unihome-cpu-high'
  location: 'global'
  properties: {
    description: 'CPU por réplica por encima del umbral durante 5 minutos.'
    severity: 2
    enabled: true
    scopes: [containerApp.id]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'cpu'
          criterionType: 'StaticThresholdCriterion'
          metricName: 'UsageNanoCores'
          metricNamespace: 'Microsoft.App/containerApps'
          operator: 'GreaterThan'
          threshold: cpuThresholdNanoCores
          timeAggregation: 'Average'
        }
      ]
    }
    actions: [
      {
        actionGroupId: actionGroup.id
      }
    ]
  }
}

resource memoryAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-unihome-memory-high'
  location: 'global'
  properties: {
    description: 'Memoria de trabajo por réplica por encima del umbral durante 5 minutos.'
    severity: 2
    enabled: true
    scopes: [containerApp.id]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'memory'
          criterionType: 'StaticThresholdCriterion'
          metricName: 'WorkingSetBytes'
          metricNamespace: 'Microsoft.App/containerApps'
          operator: 'GreaterThan'
          threshold: memoryThresholdBytes
          timeAggregation: 'Average'
        }
      ]
    }
    actions: [
      {
        actionGroupId: actionGroup.id
      }
    ]
  }
}

resource restartAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-unihome-restart'
  location: 'global'
  properties: {
    description: 'Reinicios de contenedor por encima del umbral tolerado.'
    severity: 2
    enabled: true
    scopes: [containerApp.id]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'restarts'
          criterionType: 'StaticThresholdCriterion'
          metricName: 'RestartCount'
          metricNamespace: 'Microsoft.App/containerApps'
          operator: 'GreaterThan'
          threshold: restartThreshold
          timeAggregation: 'Maximum'
        }
      ]
    }
    actions: [
      {
        actionGroupId: actionGroup.id
      }
    ]
  }
}

resource replicasAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-unihome-replicas-low'
  location: 'global'
  properties: {
    description: 'Menos réplicas que las esperadas para la configuración vigente.'
    severity: 1
    enabled: true
    scopes: [containerApp.id]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'replicas'
          criterionType: 'StaticThresholdCriterion'
          metricName: 'Replicas'
          metricNamespace: 'Microsoft.App/containerApps'
          operator: 'LessThan'
          threshold: expectedReplicas
          timeAggregation: 'Maximum'
        }
      ]
    }
    actions: [
      {
        actionGroupId: actionGroup.id
      }
    ]
  }
}

// Alerta de réplicas no saludables/reinicios anómalos. La consulta usa el
// esquema estándar de ContainerAppSystemLogs_CL; antes de desplegar se debe
// confirmar el nombre exacto de la columna en el workspace (Log_s/Reason_s).
resource unhealthyReplicasAlert 'Microsoft.Insights/scheduledQueryRules@2021-08-01' = {
  name: 'alert-unihome-unhealthy-replicas'
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    displayName: 'UniHome - réplicas no saludables'
    description: 'Eventos Unhealthy, KillingContainer o BackOff reportados por Container Apps.'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    scopes: [workspace.id]
    targetResourceTypes: ['Microsoft.OperationalInsights/workspaces']
    criteria: {
      allOf: [
        {
          query: 'ContainerAppSystemLogs_CL | where TimeGenerated > ago(5m) | where Log_s has_any ("Unhealthy", "KillingContainer", "BackOff")'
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
    actions: {
      actionGroups: [actionGroup.id]
    }
  }
}

resource http5xxAlert 'Microsoft.Insights/scheduledQueryRules@2021-08-01' = {
  name: 'alert-unihome-http-5xx'
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    displayName: 'UniHome - errores HTTP 5xx'
    description: 'Solicitudes con ResultCode 5xx en Application Insights.'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    scopes: [workspace.id]
    targetResourceTypes: ['Microsoft.OperationalInsights/workspaces']
    criteria: {
      allOf: [
        {
          query: 'AppRequests | where TimeGenerated > ago(5m) | where ResultCode startswith "5"'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: http5xxThreshold
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: [actionGroup.id]
    }
  }
}

resource latencyAlert 'Microsoft.Insights/scheduledQueryRules@2021-08-01' = {
  name: 'alert-unihome-latency-p95'
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    displayName: 'UniHome - latencia p95 anormal'
    description: 'Percentil 95 de duración de solicitudes por encima del umbral.'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    scopes: [workspace.id]
    targetResourceTypes: ['Microsoft.OperationalInsights/workspaces']
    criteria: {
      allOf: [
        {
          query: 'AppRequests | where TimeGenerated > ago(5m) | summarize P95 = percentile(DurationMs, 95)'
          timeAggregation: 'Average'
          metricMeasureColumn: 'P95'
          operator: 'GreaterThan'
          threshold: latencyThresholdMs
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: [actionGroup.id]
    }
  }
}

resource dependencyAlert 'Microsoft.Insights/scheduledQueryRules@2021-08-01' = {
  name: 'alert-unihome-dependency-failures'
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    displayName: 'UniHome - fallos de dependencias'
    description: 'Dependencias externas (MongoDB, Redis, SMTP, Cloudinary, IA) con Success=false.'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    scopes: [workspace.id]
    targetResourceTypes: ['Microsoft.OperationalInsights/workspaces']
    criteria: {
      allOf: [
        {
          query: 'AppDependencies | where TimeGenerated > ago(5m) | where Success == false'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: dependencyFailureThreshold
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: [actionGroup.id]
    }
  }
}


var logAnalyticsReaderRoleId = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '73c42c96-874c-492b-b04d-ab87d138a893')

resource unhealthyReplicasLogReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(workspace.id, unhealthyReplicasAlert.id, 'log-reader')
  scope: workspace
  properties: {
    principalId: unhealthyReplicasAlert.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: logAnalyticsReaderRoleId
  }
}

resource http5xxLogReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(workspace.id, http5xxAlert.id, 'log-reader')
  scope: workspace
  properties: {
    principalId: http5xxAlert.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: logAnalyticsReaderRoleId
  }
}

resource latencyLogReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(workspace.id, latencyAlert.id, 'log-reader')
  scope: workspace
  properties: {
    principalId: latencyAlert.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: logAnalyticsReaderRoleId
  }
}

resource dependencyLogReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(workspace.id, dependencyAlert.id, 'log-reader')
  scope: workspace
  properties: {
    principalId: dependencyAlert.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: logAnalyticsReaderRoleId
  }
}

output actionGroupId string = actionGroup.id
output monitoredContainerAppId string = containerApp.id
output workspaceId string = workspace.id
