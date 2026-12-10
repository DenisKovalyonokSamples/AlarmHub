// AlarmHub on Azure Container Apps.
//
// One file on purpose: the whole environment (registry, database, broker, secrets and the five
// services) is visible at once, which keeps the review honest for a portfolio-sized system.
// Production hardening that is intentionally left out: private networking, zone redundancy and
// per-service managed identities.
targetScope = 'resourceGroup'

@description('Azure region for every resource.')
param location string = resourceGroup().location

@description('Short prefix used in resource names; must be globally unique for the registry and key vault.')
@minLength(5)
@maxLength(20)
param namePrefix string = 'alarmhub'

@description('Container image tag deployed to every app (the pipeline pushes this tag).')
param imageTag string = 'latest'

@description('PostgreSQL administrator login.')
param postgresAdminLogin string = 'alarmadmin'

@secure()
@description('PostgreSQL administrator password; at least 8 characters with three character classes.')
@minLength(8)
param postgresAdminPassword string

@secure()
@description('Secret issued to the machine-to-machine OAuth client used by scripts and tests.')
@minLength(8)
param demoClientSecret string

@description('Address that receives alerts. Leave empty to skip the alert rules.')
param alertEmail string = ''


// Static Web Apps are not offered in every region, so the two sites stay in Western Europe.
var webLocation = 'westeurope'

var postgresServerName = '${namePrefix}-pg'
var serviceBusNamespaceName = '${namePrefix}-sb'
// Both names must be globally unique, so a stable suffix of the resource group is appended; this keeps
// redeployments idempotent while avoiding collisions with anyone else using the same prefix.
var registryName = '${replace(namePrefix, '-', '')}${uniqueString(resourceGroup().id)}'
var keyVaultName = '${namePrefix}-${uniqueString(resourceGroup().id)}'
var environmentName = '${namePrefix}-env'
var identityName = '${namePrefix}-identity'
var logAnalyticsName = '${namePrefix}-logs'

// Database names created below; kept in one place so the connection strings cannot drift.
var databases = [
  'alarmhub_api'
  'alarmhub_ingest'
  'alarmhub_processing'
  'alarmhub_notifications'
  'alarmhub_identity'
]

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: logAnalyticsName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

// Traces and business metrics go to Application Insights, which writes into the same workspace as
// the container logs: one place to look when an alarm stops moving.
resource applicationInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${namePrefix}-appi'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: environmentName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalytics.properties.customerId
        sharedKey: logAnalytics.listKeys().primarySharedKey
      }
    }
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: registryName
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
  }
}

resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2023-12-01-preview' = {
  name: postgresServerName
  location: location
  sku: {
    name: 'Standard_B1ms'
    tier: 'Burstable'
  }
  properties: {
    version: '16'
    administratorLogin: postgresAdminLogin
    administratorLoginPassword: postgresAdminPassword
    storage: {
      storageSizeGB: 32
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled'
    }
  }
}

// Bicep's bundled type index does not know this child resource yet; the properties below are the
// documented ones for a flexible server firewall rule.
#disable-next-line BCP081
resource postgresFirewall 'Microsoft.DBforPostgreSQL/flexibleServers/firewalls@2022-12-01' = {
  parent: postgres
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource postgresDatabases 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2023-12-01-preview' = [for name in databases: {
  parent: postgres
  name: name
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}]

resource serviceBus 'Microsoft.ServiceBus/namespaces@2022-10-01-preview' = {
  name: serviceBusNamespaceName
  location: location
  sku: {
    name: 'Standard'
    tier: 'Standard'
  }
}

resource deviceEventsTopic 'Microsoft.ServiceBus/namespaces/topics@2022-10-01-preview' = {
  parent: serviceBus
  name: 'device-events'
}

resource deviceEventsSubscription 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2022-10-01-preview' = {
  parent: deviceEventsTopic
  name: 'processing'
  properties: {
    deadLetteringOnMessageExpiration: true
    maxDeliveryCount: 10
  }
}

resource incidentsTopic 'Microsoft.ServiceBus/namespaces/topics@2022-10-01-preview' = {
  parent: serviceBus
  name: 'incidents'
}

resource incidentsSubscription 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2022-10-01-preview' = {
  parent: incidentsTopic
  name: 'notifications'
  properties: {
    deadLetteringOnMessageExpiration: true
    maxDeliveryCount: 10
  }
}

// The apps read every secret through this identity; no connection string lives in the templates.
resource appsIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: identityName
  location: location
}

resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: keyVaultName
  location: location
  properties: {
    sku: {
      family: 'A'
      name: 'standard'
    }
    tenantId: subscription().tenantId
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
  }
}

resource keyVaultSecretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(keyVault.id, appsIdentity.id, 'Key Vault Secrets User')
  scope: keyVault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
    principalId: appsIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource registryPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, appsIdentity.id, 'AcrPull')
  scope: registry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
    principalId: appsIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

var postgresHost = '${postgresServerName}.postgres.database.azure.com'
var serviceBusConnectionString = 'Endpoint=sb://${serviceBusNamespaceName}.servicebus.windows.net/;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=${serviceBus.listKeys().primaryKey}'

resource secrets 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = [for name in databases: {
  parent: keyVault
  name: name
  properties: {
    value: 'Host=${postgresHost};Port=5432;Database=${name};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require'
  }
}]

resource serviceBusSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'servicebus-connection'
  properties: {
    value: serviceBusConnectionString
  }
}

resource demoClientSecretEntry 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'demo-client-secret'
  properties: {
    value: demoClientSecret
  }
}

@description('Creates one container app per service, all sharing the environment and identity.')
module apps 'apps.bicep' = {
  name: 'alarmhub-apps'
  params: {
    location: location
    environmentId: environment.id
    identityId: appsIdentity.id
    registryLoginServer: registry.properties.loginServer
    imageTag: imageTag
    keyVaultUri: keyVault.properties.vaultUri
    consoleOrigin: 'https://${web.outputs.consoleHostName}'
    portalOrigin: 'https://${web.outputs.portalHostName}'
    appInsightsConnectionString: applicationInsights.properties.ConnectionString
  }
  dependsOn: [
    keyVaultSecretsUser
    registryPull
    secrets
    serviceBusSecret
    demoClientSecretEntry
    postgresDatabases
    deviceEventsSubscription
    incidentsSubscription
  ]
}

// Alerts are optional so a throwaway environment does not page anyone.
module alerts 'alerts.bicep' = if (!empty(alertEmail)) {
  name: 'alarmhub-alerts'
  params: {
    alertEmail: alertEmail
    serviceBusId: serviceBus.id
    postgresId: postgres.id
    appIds: apps.outputs.appIds
  }
}

// The browser applications are static: the pipeline uploads the bundle and writes /config.json with
// the addresses of this environment, so one artifact serves any deployment.
module web 'web.bicep' = {
  name: 'alarmhub-web'
  params: {
    location: webLocation
    namePrefix: namePrefix
  }
}

output apiUrl string = apps.outputs.apiFqdn
output identityUrl string = apps.outputs.identityFqdn
output ingestUrl string = apps.outputs.ingestFqdn
output processingUrl string = apps.outputs.processingFqdn
output notificationsUrl string = apps.outputs.notificationsFqdn
output registryLoginServer string = registry.properties.loginServer
output keyVaultName string = keyVault.name
output postgresHost string = postgresHost
output serviceBusNamespace string = serviceBus.name
output consoleUrl string = 'https://${web.outputs.consoleHostName}'
output portalUrl string = 'https://${web.outputs.portalHostName}'

