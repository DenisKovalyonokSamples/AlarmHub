// The five services, one container app each.
//
// Every app pulls its image with the shared user-assigned identity and reads configuration from Key
// Vault through secretRef, so no connection string is stored in the deployment history.
targetScope = 'resourceGroup'

param location string
param environmentId string
param identityId string
param registryLoginServer string
param imageTag string
param keyVaultUri string
@description('Public origin of the operations console.')
param consoleOrigin string

@description('Public origin of the customer portal.')
param portalOrigin string

@secure()
@description('Application Insights connection string; empty disables the exporter.')
param appInsightsConnectionString string = ''

var imageRoot = '${registryLoginServer}/alarmhub'

// Each app is written out explicitly instead of looping over a configuration array: the environment
// variables differ per service (authority, broker, database) and explicit wiring is easier to review.

resource apiApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'alarmhub-api'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    managedEnvironmentId: environmentId
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
        transport: 'http'
      }
      registries: [
        {
          server: registryLoginServer
          identity: identityId
        }
      ]
      secrets: [
        { name: 'postgres', keyVaultUrl: '${keyVaultUri}secrets/alarmhub_api', identity: identityId }
      ]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: '${imageRoot}-api:${imageTag}'
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
            { name: 'ConnectionStrings__AlarmHub', secretRef: 'postgres' }
            { name: 'Auth__Authority', value: 'https://alarmhub-identity' }
            { name: 'Services__IngestBaseAddress', value: 'http://alarmhub-ingest' }
            { name: 'Services__ProcessingBaseAddress', value: 'http://alarmhub-processing' }
            { name: 'Cors__AllowedOrigins__0', value: consoleOrigin }
            { name: 'Cors__AllowedOrigins__1', value: portalOrigin }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 3
      }
    }
  }
}

resource identityApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'alarmhub-identity'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    managedEnvironmentId: environmentId
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
        transport: 'http'
      }
      registries: [
        {
          server: registryLoginServer
          identity: identityId
        }
      ]
      secrets: [
        { name: 'postgres', keyVaultUrl: '${keyVaultUri}secrets/alarmhub_identity', identity: identityId }
        { name: 'demo-secret', keyVaultUrl: '${keyVaultUri}secrets/demo-client-secret', identity: identityId }
      ]
    }
    template: {
      containers: [
        {
          name: 'identity'
          image: '${imageRoot}-identity:${imageTag}'
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
            { name: 'ConnectionStrings__Identity', secretRef: 'postgres' }
            { name: 'Identity__DemoClientSecret', secretRef: 'demo-secret' }
            { name: 'Cors__AllowedOrigins__0', value: consoleOrigin }
            { name: 'Cors__AllowedOrigins__1', value: portalOrigin }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 2
      }
    }
  }
}

resource ingestApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'alarmhub-ingest'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    managedEnvironmentId: environmentId
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
        transport: 'http'
      }
      registries: [
        {
          server: registryLoginServer
          identity: identityId
        }
      ]
      secrets: [
        { name: 'postgres', keyVaultUrl: '${keyVaultUri}secrets/alarmhub_ingest', identity: identityId }
        { name: 'servicebus', keyVaultUrl: '${keyVaultUri}secrets/servicebus-connection', identity: identityId }
      ]
    }
    template: {
      containers: [
        {
          name: 'ingest'
          image: '${imageRoot}-ingest:${imageTag}'
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
            { name: 'ConnectionStrings__Ingest', secretRef: 'postgres' }
            { name: 'ConnectionStrings__ServiceBus', secretRef: 'servicebus' }
            { name: 'Services__ApiBaseAddress', value: 'http://alarmhub-api' }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 3
      }
    }
  }
}

resource processingApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'alarmhub-processing'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    managedEnvironmentId: environmentId
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
        transport: 'http'
      }
      registries: [
        {
          server: registryLoginServer
          identity: identityId
        }
      ]
      secrets: [
        { name: 'postgres', keyVaultUrl: '${keyVaultUri}secrets/alarmhub_processing', identity: identityId }
        { name: 'servicebus', keyVaultUrl: '${keyVaultUri}secrets/servicebus-connection', identity: identityId }
      ]
    }
    template: {
      containers: [
        {
          name: 'processing'
          image: '${imageRoot}-processing:${imageTag}'
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
            { name: 'ConnectionStrings__Processing', secretRef: 'postgres' }
            { name: 'ConnectionStrings__ServiceBus', secretRef: 'servicebus' }
            { name: 'Services__ApiBaseAddress', value: 'http://alarmhub-api' }
            { name: 'Auth__Authority', value: 'http://alarmhub-identity' }
            { name: 'Cors__AllowedOrigins__0', value: consoleOrigin }
            { name: 'Cors__AllowedOrigins__1', value: portalOrigin }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 2
      }
    }
  }
}

resource notificationsApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'alarmhub-notifications'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    managedEnvironmentId: environmentId
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
        transport: 'http'
      }
      registries: [
        {
          server: registryLoginServer
          identity: identityId
        }
      ]
      secrets: [
        { name: 'postgres', keyVaultUrl: '${keyVaultUri}secrets/alarmhub_notifications', identity: identityId }
        { name: 'servicebus', keyVaultUrl: '${keyVaultUri}secrets/servicebus-connection', identity: identityId }
      ]
    }
    template: {
      containers: [
        {
          name: 'notifications'
          image: '${imageRoot}-notifications:${imageTag}'
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
            { name: 'ConnectionStrings__Notifications', secretRef: 'postgres' }
            { name: 'ConnectionStrings__ServiceBus', secretRef: 'servicebus' }
            { name: 'Notifications__DefaultRecipient', value: 'operations@alarmhub.example' }
            { name: 'Auth__Authority', value: 'http://alarmhub-identity' }
            { name: 'Cors__AllowedOrigins__0', value: consoleOrigin }
            { name: 'Cors__AllowedOrigins__1', value: portalOrigin }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 2
      }
    }
  }
}

output apiFqdn string = apiApp.properties.configuration.ingress.fqdn
output identityFqdn string = identityApp.properties.configuration.ingress.fqdn
output ingestFqdn string = ingestApp.properties.configuration.ingress.fqdn
output processingFqdn string = processingApp.properties.configuration.ingress.fqdn
output notificationsFqdn string = notificationsApp.properties.configuration.ingress.fqdn

output appIds array = [
  apiApp.id
  identityApp.id
  ingestApp.id
  processingApp.id
  notificationsApp.id
]
