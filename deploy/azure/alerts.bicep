// Alerts that would wake somebody up if this ran a real monitoring centre.
//
// Three things actually hurt an alarm platform: a panel that stops reporting (dead-lettered messages),
// a service that keeps crashing, and a database that runs out of room. Everything else can wait until
// the morning.
targetScope = 'resourceGroup'

@description('Address that receives the alerts.')
param alertEmail string

@description('Resource id of the Service Bus namespace.')
param serviceBusId string

@description('Resource id of the PostgreSQL flexible server.')
param postgresId string

@description('Resource ids of the container apps that must stay up.')
param appIds array

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'alarmhub-oncall'
  location: 'global'
  properties: {
    groupShortName: 'alarmhub'
    enabled: true
    emailReceivers: [
      {
        name: 'oncall-email'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

// A dead-lettered message means the pipeline could not process a panel event: a customer's alarm may
// never have become an incident.
resource deadLetters 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alarmhub-servicebus-deadletters'
  location: 'global'
  properties: {
    description: 'A device event or incident could not be processed and was dead-lettered.'
    severity: 1
    enabled: true
    scopes: [serviceBusId]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'DeadletteredMessages'
          metricName: 'DeadletteredMessages'
          operator: 'GreaterThan'
          threshold: 0
          timeAggregation: 'Maximum'
          criterionType: 'StaticThresholdCriterion'
        }
      ]
    }
    actions: [{ actionGroupId: actionGroup.id }]
  }
}

// Restarts are the cheapest early warning that a service is crash-looping after a deployment.
resource restarts 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alarmhub-app-restarts'
  location: 'global'
  properties: {
    description: 'A service restarted more than three times in fifteen minutes.'
    severity: 2
    enabled: true
    scopes: appIds
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.MultipleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'Restarts'
          metricName: 'RestartCount'
          operator: 'GreaterThan'
          threshold: 3
          timeAggregation: 'Total'
          criterionType: 'StaticThresholdCriterion'
        }
      ]
    }
    actions: [{ actionGroupId: actionGroup.id }]
  }
}

resource cpu 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alarmhub-postgres-cpu'
  location: 'global'
  properties: {
    description: 'The database is above 80% CPU for fifteen minutes; queries are already slowing down.'
    severity: 2
    enabled: true
    scopes: [postgresId]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'Cpu'
          metricName: 'cpu_percent'
          operator: 'GreaterThan'
          threshold: 80
          timeAggregation: 'Average'
          criterionType: 'StaticThresholdCriterion'
        }
      ]
    }
    actions: [{ actionGroupId: actionGroup.id }]
  }
}

resource storage 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alarmhub-postgres-storage'
  location: 'global'
  properties: {
    description: 'The database is above 85% storage; tomorrow it stops accepting writes.'
    severity: 1
    enabled: true
    scopes: [postgresId]
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'Storage'
          metricName: 'storage_percent'
          operator: 'GreaterThan'
          threshold: 85
          timeAggregation: 'Average'
          criterionType: 'StaticThresholdCriterion'
        }
      ]
    }
    actions: [{ actionGroupId: actionGroup.id }]
  }
}

output actionGroupId string = actionGroup.id

