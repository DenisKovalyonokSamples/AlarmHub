# AlarmHub on Azure Container Apps

Everything the platform needs, in two Bicep files:

| Resource | Why |
|---|---|
| Container Registry (Basic) | holds the five service images the pipeline builds |
| Container Apps environment + Log Analytics | runtime for the services, logs in one workspace |
| PostgreSQL flexible server (B1ms, 32 GB) | one database per service: `alarmhub_api`, `alarmhub_ingest`, `alarmhub_processing`, `alarmhub_notifications`, `alarmhub_identity` |
| Service Bus (Standard) | topics `device-events` (subscription `processing`) and `incidents` (subscription `notifications`), dead-lettering on expiry |
| Application Insights (workspace-based) | traces and business metrics; every app receives `APPLICATIONINSIGHTS_CONNECTION_STRING` |
| Key Vault (RBAC) | connection strings and the demo client secret; the apps read them with a managed identity |
| User-assigned managed identity | pulls images (`AcrPull`) and reads secrets (`Key Vault Secrets User`) |
| Five container apps | api, identity, ingest, processing, notifications вЂ” all on port 8080 |

`main.bicep` owns the platform, `apps.bicep` owns the services. Keeping the services separate means a
new service is a small, reviewable addition rather than a diff in a 400-line template.

## What the template deliberately leaves out

This is a portfolio deployment, not a production landing zone. Before a real customer:

- private networking (VNet injection, private endpoints for PostgreSQL/Service Bus/Key Vault) and
  internal-only ingress behind API Management or Front Door;
- one managed identity per service instead of a shared one;
- zone redundancy, geo-restore and PITR retention beyond 7 days;
- a custom domain and a CDN in front of the two static sites;
- alerts and dashboards in Azure Monitor.

The comments in the templates mark these gaps so a reviewer sees them as decisions, not oversights.

## Deploy

```powershell
# 1. Sign in and pick the subscription
az login
az account set --subscription "<subscription-id>"

# 2. Create the resource group
az group create --name rg-alarmhub --location westeurope

# 3. Build and push the images the apps will run (the CI pipeline does the same on every push)
$registry = az acr list -g rg-alarmhub --query "[0].loginServer" -o tsv   # after the first deployment
az acr login --name $registry
foreach ($service in 'api','identity','ingest','processing','notifications') {
    docker build -f "src/AlarmHub.$($service[0].ToString().ToUpper() + $service.Substring(1))/Dockerfile" -t "$registry/alarmhub-$service:latest" .
    docker push "$registry/alarmhub-$service:latest"
}

# 4. Deploy the infrastructure and the apps
az deployment group create `
  --resource-group rg-alarmhub `
  --template-file deploy/azure/main.bicep `
  --parameters namePrefix=alarmhub `
               postgresAdminPassword="<strong-password>" `
               demoClientSecret="<strong-secret>" `
               imageTag=latest

# 5. Read the endpoints
az deployment group show -g rg-alarmhub -n main --query properties.outputs
```

## The two browser applications

`web.bicep` creates `alarmhub-console` and `alarmhub-portal` as Static Web Apps. They are free, need no
runtime and are deployed by uploading the built bundle, which is exactly what the pipeline does:

1. `npm ci` and `npm run build` for both apps;
2. `/config.json` is written into `dist/` with the addresses of this environment, so the same bundle
   can be redeployed elsewhere without a rebuild;
3. `Azure/static-web-apps-deploy` uploads `web/console/dist` and `web/portal/dist`.

## Observability in Azure

Application Insights is created in the same template and its connection string is handed to every
container app. The services keep the OTLP exporter for local runs and add the Azure Monitor exporter
when that variable is present, so a deployment needs no code change — only the connection string that
the template already provides.

The counters from the README (`incidents_opened`, `notifications_sent`, `notifications_deferred`,
`device_events_throttled`) arrive as custom metrics, which is what a business alert should watch:
`notifications_sent` flat for fifteen minutes means the platform is silent while alarms keep coming.

The services allow these two origins through `Cors__AllowedOrigins__0/__1`, which the template fills
from the static site host names, so CORS follows the deployment instead of a hardcoded list.

Two repository secrets hold the deployment tokens, taken from `az staticwebapp secrets list
--name alarmhub-console --query properties.apiKey -o tsv` (and the portal equivalent):

| Secret | Used by |
|---|---|
| `AZURE_STATIC_WEB_APPS_API_TOKEN_CONSOLE` | upload of the console bundle |
| `AZURE_STATIC_WEB_APPS_API_TOKEN_PORTAL` | upload of the portal bundle |

The deployment creates the databases but not their schema: the pipeline runs
`dotnet ef database update` per service (see `.github/workflows/deploy.yml`), which is why the
services no longer migrate on startup.

## Parameters

| Name | Default | Notes |
|---|---|---|
| `namePrefix` | `alarmhub` | resource name prefix, 5вЂ“20 characters |
| `location` | resource group location | |
| `imageTag` | `latest` | tag the pipeline pushes |
| `postgresAdminLogin` | `alarmadmin` | |
| `postgresAdminPassword` | вЂ” | secure, at least 8 characters |
| `demoClientSecret` | вЂ” | secure, used by the machine-to-machine OAuth client |
| consoleOrigin | `http://localhost:5173` | origin allowed by the services' CORS policy |
| lertEmail | empty | when set, lerts.bicep creates the action group and four metric alerts |

## Costs

With the defaults (B1ms PostgreSQL, Basic registry, Standard Service Bus, five small container apps
scaled to one replica) the environment runs at roughly в‚¬55вЂ“70 per month in West Europe. Scale to zero
is not used on purpose: the consumers must keep reading the broker, and cold starts would delay alarm
processing.

