// The two browser applications: the operations console and the customer portal.
//
// Static Web Apps suit them: the bundles are static files, the identity flow happens in the browser
// and the addresses of the APIs come from /config.json, which the pipeline writes per environment.
targetScope = 'resourceGroup'

@description('Azure region; Static Web Apps accept a short list of regions, westeurope is the closest.')
param location string = 'westeurope'

@description('Prefix for the two app names; must be unique per subscription and region.')
@minLength(5)
@maxLength(20)
param namePrefix string = 'alarmhub'

resource consoleApp 'Microsoft.Web/staticSites@2023-12-01' = {
  name: '${namePrefix}-console'
  location: location
  sku: {
    name: 'Free'
    tier: 'Free'
  }
  properties: {
    // No linked back end: the console is a pure client of the APIs.
    provider: 'Custom'
  }
}

resource portalApp 'Microsoft.Web/staticSites@2023-12-01' = {
  name: '${namePrefix}-portal'
  location: location
  sku: {
    name: 'Free'
    tier: 'Free'
  }
  properties: {
    provider: 'Custom'
  }
}

@description('Public host name of the console.')
output consoleHostName string = consoleApp.properties.defaultHostname

@description('Public host name of the customer portal.')
output portalHostName string = portalApp.properties.defaultHostname

// The deployment tokens are not emitted as outputs on purpose: a secret in the deployment history is
// a leak. The pipeline reads them with `az staticwebapp secrets list --name <app>` instead.
