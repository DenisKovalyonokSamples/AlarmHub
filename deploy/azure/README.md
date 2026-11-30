# AlarmHub on Azure Container Apps

Everything the platform needs, in two Bicep files:

| Resource | Why |
|---|---|
| Container Registry (Basic) | holds the five service images the pipeline builds |
| Container Apps environment + Log Analytics | runtime for the services, logs in one workspace |
| PostgreSQL flexible server (B1ms, 32 GB) | one database per service: `alarmhub_api`, `alarmhub_ingest`, `alarmhub_processing`, `alarmhub_notifications`, `alarmhub_identity` |
| Service Bus (Standard) | topics `device-events` (subscription `processing`) and `incidents` (subscription `notifications`), dead-lettering on expiry |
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
- the React console, which is a static site and belongs on Static Web Apps or a CDN;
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

