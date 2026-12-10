# AlarmHub

[![CI](https://github.com/DenisKovalyonokSamples/AlarmHub/actions/workflows/ci.yml/badge.svg)](https://github.com/DenisKovalyonokSamples/AlarmHub/actions/workflows/ci.yml) [![Console E2E](https://github.com/DenisKovalyonokSamples/AlarmHub/actions/workflows/e2e.yml/badge.svg)](https://github.com/DenisKovalyonokSamples/AlarmHub/actions/workflows/e2e.yml)

Alarm lifecycle platform for a security company: customers, protected sites, alarm panels,
device telemetry, incidents and operator notifications, built as an event-driven .NET 10
microservice system.

The project is a portfolio piece that mirrors a real alarm-business domain (panels, zones,
tamper faults, monitoring) and demonstrates the engineering practices behind it: transactional
outbox, idempotent consumers, dead-lettering, scope-based authorization, OpenTelemetry tracing
across a broker hop and Testcontainers-based tests.

## Architecture

```mermaid
flowchart LR
    Panel[Alarm panel] -->|POST /device-events + X-Panel-Key| Ingest
    Ingest[(Ingest DB<br/>device_events + outbox)] -->|outbox dispatcher| SB1[[device-events topic]]
    SB1 --> Processing

    Processing[Processing service] -->|panel directory| Api
    Processing[(Processing DB<br/>incidents + inbox + outbox)] -->|outbox dispatcher| SB2[[incidents topic]]
    SB2 --> Notifications
    Notifications[(Notifications DB<br/>delivery history)] -->|e-mail provider| Recipient[Operator / customer]

    Api[API service] --> ApiDb[(API DB<br/>customers, sites, panels, sensors)]
    Identity[Identity service<br/>OpenIddict] -.->|JWTs| Api
    Identity -.->|JWTs| Ingest

    OTel[[OTel collector]]:::obs
    Ingest -.-> OTel
    Processing -.-> OTel
    Notifications -.-> OTel
    Api -.-> OTel

    classDef obs stroke-dasharray: 3 3;
```

Every service owns its database. Nothing is shared except the integration contracts in
`AlarmHub.Contracts`; cross-service reads go through the API's internal directory endpoint.

## Services

| Service | Responsibility | Database |
|---|---|---|
| `AlarmHub.Api` | Customers → sites → panels → sensors, panel API keys, incident queries | `alarmhub_api` |
| `AlarmHub.Ingest` | Accepts device telemetry, verifies panel keys, stores raw events, publishes `DeviceEventReceivedV1` | `alarmhub_ingest` |
| `AlarmHub.Processing` | Rules engine: turns events into incidents, publishes `IncidentOpenedV1` | `alarmhub_processing` |
| `AlarmHub.Notifications` | Delivers incident alerts, records delivery history | `alarmhub_notifications` |
| `AlarmHub.Identity` | OAuth 2.0 token endpoint (OpenIddict), scopes `alarms.read`, `alarms.write`, `devices.ingest` | `alarmhub_identity` |
| `AlarmHub.Contracts` | Versioned integration events shared by all services | — |

## How the reliability patterns fit together

- **Idempotency.** `DeviceEventRecord.EventId` is the primary key, so a retrying panel gets `200 duplicate`
  instead of a second row. Processing keeps an inbox table for the same reason.
- **Transactional outbox.** The business row and the pending integration event are committed in one
  `SaveChanges`; a background dispatcher publishes and stamps the row. No dual writes, no lost events.
- **Dead-lettering.** Unknown panels and unreadable bodies are dead-lettered with a reason instead of
  being retried forever.
- **Per-panel rate limiting.** A device with a stuck retry loop cannot push real alarms out of the
  queue: the ingest endpoint allows 120 events per minute per panel key (`RateLimit` in
  `appsettings.json`), answers `429` with `Retry-After`, and counts the refusals in a metric.
- **Per-client rate limiting.** The operations API allows 300 requests per minute per OAuth client, so
  one runaway script cannot starve the console. Probes and the internal routes are outside the limiter:
  throttling a readiness check would pull a healthy app out of rotation.
- **Separate liveness and readiness.** `/health/live` answers as long as the process runs;
  `/health/ready` also proves the database is reachable, which is what a load balancer should use.
- **Tracing.** The outbox row stores the W3C `traceparent`, the dispatcher resumes it before publishing
  and consumers continue it, so one trace covers `ingest → processing → notifications`.
- **Authorization.** Tokens are validated against the identity service (or Auth0 via `Auth:Authority`);
  endpoints require the narrowest scope they need.

## Authentication

Two flows are enabled on the identity service, and they exist for different callers.

| Flow | Caller | Why |
|---|---|---|
| **Client credentials** | Smoke scripts, service-to-service jobs | A machine has no user; the scope is the whole story |
| **Authorization code + PKCE** | Operations console, (future) customer portal | A human signs in once; the browser never sees a client secret |
| **Password** | Local console only | One-click sign-in while the console is being built; disabled in production |

The sign-in form is served by `AlarmHub.Identity` at `GET /connect/authorize`, not by the SPA. The
password therefore never leaves the identity host, and the flow works with nothing but a browser:
`GET` renders the form with the original query string preserved, `POST` validates the credentials
and answers the authorization request with a code. The token endpoint exchanges that code (and,
later, the refresh token) without the caller having to present a secret.

PKCE is enforced for the public SPA client (`Requirements.Features.ProofKeyForCodeExchange`), because
without it anyone who can read the redirect could replay the code. Redirect URIs are allow-listed per
client in `IdentitySeeder`, and the seed is self-healing: changing scopes or grant types in code
updates the stored client on the next start.

## Run it locally

Prerequisites: .NET 10 SDK, Docker Desktop.

```bash
# Postgres + SQL Edge + Service Bus emulator + OTel collector
docker compose up -d

# Build and start the five services against the emulator
pwsh scripts/dev/run-local.ps1
```

Then exercise the pipeline:

```bash
pwsh scripts/dev/scenario.ps1        # customer -> site -> panel -> sensor -> device event
pwsh scripts/dev/verify-pipeline.ps1 # incidents, notifications and outbox rows from Postgres
pwsh scripts/dev/get-token.ps1       # client-credentials token from the identity service
pwsh scripts/dev/fire-alarm.ps1      # one alarm, to follow a single trace
```

Endpoints:

| Endpoint | Auth | Purpose |
|---|---|---|
| `POST /api/customers`, `GET /api/customers/{id}` | `alarms.write` / `alarms.read` | Customer registry |
| `POST /api/sites`, `GET /api/sites/{id}` | `alarms.write` / `alarms.read` | Protected sites |
| `POST /api/panels`, `GET /api/panels/{id}`, `POST /api/panels/{id}/sensors` | `alarms.write` / `alarms.read` | Hardware and zones |
| `POST /device-events` (ingest) | `X-Panel-Key` header | Panel telemetry |
| `POST /connect/token` (identity) | client credentials | Access tokens |
| `/health/live`, `/health/ready` | anonymous | Probes |

## Operations console

`web/console` is a React 19 + TypeScript (Vite) single page app for the operations team and for
installers. It signs in through the identity host (authorization code + PKCE) and never sees a password.

| View | What it does |
|---|---|
| Incidents | live queue with status filter, device-event timeline, acknowledge and close |
| Overview | queue size, reaction times, 30-minute breaches and a per-severity breakdown |
| Customers | customer → site → panel → zones, with an inline form to wire a new zone |
| Notifications | delivery history with the provider error and a retry for failed messages |

The panel view also drives the demo: pick a registered panel, press **Trigger test alarm** and the event
travels ingest → Service Bus → processing → notifications exactly like real hardware.

![Panel zones](docs/console-zones.png)

A panel that stops sending heartbeats is switched to **offline** after 15 minutes (configurable through
`Panels:OfflineAfterMinutes`), because a site that looks protected while it is not is the worst failure
for an alarm company. The sweep runs every minute in the API service and the console shows the result
next to the panel.

### Quiet hours

A site can carry a quiet window (`PUT /api/sites/{id}/quiet-hours` with `23:00` and `07:00`, in the
site's own time zone). Inside the window only alarm-severity incidents may wake the contacts; the rest
stays in the queue for the morning. The window wraps around midnight, and a zero-length window is
refused rather than silently meaning "quiet all day".

Delivery honours the window: the notification service reads the site policy
(`/internal/sites/{id}/notification-policy`), converts the current time into the site's zone and wakes
the contacts only for alarm-severity incidents. Everything else inside the window goes to the
operations inbox, so a tamper at 03:00 does not cost the customer a night's sleep while a break-in
still calls.

Arming decides what an alarm is: zone activity on an **armed** panel opens an incident, the same
activity on a **disarmed** panel is stored with the raw telemetry but does not page anyone. Panels
report the state through their own telemetry (`Armed` / `Disarmed` events) and an operator can change
it from the console; both paths write the same column.


```powershell
cd web/console
npm install
npm run dev            # http://localhost:5173
```

`web/console/e2e/console.smoke.mjs` drives the whole story with Playwright (sign-in, onboarding,
simulated alarm, acknowledge, close, overview, directory, zones, deliveries, retry) and runs in the
Console E2E workflow on every push that touches the platform.

Both browser applications are public OAuth clients of the same identity service, so the
authorization-code flow with PKCE lives once in `web/shared/auth.ts`; each app only supplies its client
id, scopes and storage namespace.

## Customer portal

`web/portal` is a second, deliberately small SPA for the site owner: it lists the panels registered
to their account and arms or disarms them. It has its own identity registration
(`alarmhub-portal-spa`), its own origin (port 5174) and only the `portal.read` / `portal.write`
scopes, so a portal token cannot reach the operations endpoints and a console token cannot read
customer data.

![Customer portal](docs/portal-armed.png)

```powershell
cd web/portal
npm install
npm run dev            # http://localhost:5174
```

The API resolves the customer from the e-mail claim of the signed-in account and filters every query
by it; a panel of another customer answers 404, not 403, because its existence is none of the caller's
business.

The customer also edits the site from the portal: the display name and the quiet window, with the
same rules the operator API enforces (another customer's site answers 404, a zero-length window is
refused). The notification service picks the change up on the next incident — there is nothing to
redeploy.

![Portal site settings](docs/portal-settings.png)

The portal also shows the customer's **recent alarms**, and expanding one reveals the same timeline the
operators see (device event, opening, acknowledgement, closure). The API resolves the customer's sites
and asks processing only for those, through internal routes that never widen the filter: an empty scope
returns nothing rather than the whole history, and an incident of another customer is a 404.

![Customer alarm history](docs/portal-history.png)

Each site also keeps its own **alert contacts**: the people who are called when an incident opens. The
customer maintains the list in the portal, the operations side can see the same list, and the
notification service reads it through `/internal/sites/{id}/contacts` instead of keeping a copy.

Delivery follows the list: one message per contact, one row per recipient (so a redelivered message
only reaches the people who have not been notified yet). A site without contacts falls back to the
operations inbox, and if the API is unreachable the alert still goes out there rather than being lost.

![Alert contacts](docs/portal-contacts.png)

## Tests

```bash
dotnet test AlarmHub.slnx
```

- **Unit** — alarm policy and domain invariants.
- **Architecture** — contracts must not depend on infrastructure, domain must not reach into EF Core,
  and the test projects may not introduce a literal URL or e-mail
  (`TestConfigurationRules`).
- **Integration** — API and ingest booted against throwaway PostgreSQL containers; idempotency and
  HTTP contracts verified over real HTTP.

The browser smoke runs keep their screenshots in `web/*/e2e/artifacts`, which is ignored by git and
uploaded by CI. The images this README shows are curated on purpose: regenerating documentation on
every run would turn the diff into noise and hide the change under review.

Host names, origins and addresses the tests need live in `tests/AlarmHub.TestSupport/appsettings.test.json`
and are read through `TestSettings`, for the same reason the services read `appsettings.json`: changing an
environment must not mean editing test code.


## Retention

Two daily sweeps keep the databases honest without touching work in progress:

- **Incidents.** Closed incidents older than `Retention:IncidentRetentionDays` (default 365) are removed.
  Open incidents are never touched, however old: an incident nobody closed is a bug, not history.
- **Notifications.** Sent deliveries older than `Retention:SentRetentionDays` (default 90) are removed;
  failed and pending rows stay until somebody looks at them.

Both sweeps run once at startup and then every `Retention:SweepIntervalHours`. A failed sweep logs a
warning and waits for the next tick instead of stopping the timer.

The service levels are also available as CSV for a spreadsheet, with the same thirty-day window the
JSON endpoint uses:

```bash
curl -H "Authorization: Bearer $TOKEN" http://localhost:5083/api/incidents/metrics/export
# severity,opened,acknowledged,closed,mean_time_to_acknowledge_minutes,mean_time_to_close_minutes
# Alarm,53,38,27,0.6,0.8
```

## Observability

Traces answer "what happened to this alarm"; the counters answer "is the platform behaving". Both
leave the services through the same OTLP pipeline:

| Meter | Counter | Why it matters |
|---|---|---|
| `AlarmHub.Ingest` | `device_events_accepted` | the real traffic a site generates |
| `AlarmHub.Ingest` | `device_events_duplicate` | panels retry; a flat line means retries are unmanaged |
| `AlarmHub.Ingest` | `device_events_throttled` | one panel is pushing too hard |
| `AlarmHub.Processing` | `incidents_opened{severity}` | the alarm mix, and the input to staffing |
| `AlarmHub.Notifications` | `notifications_sent` | deliveries that actually left |
| `AlarmHub.Notifications` | `notifications_deferred` | alerts quiet hours kept for the morning |

Locally the collector prints both pipelines, so the counters are visible without any account. In Azure
the same telemetry also leaves through the Azure Monitor exporter, which is enabled by
`APPLICATIONINSIGHTS_CONNECTION_STRING` — present only in the deployment, so local runs are unaffected:

```bash
docker logs alarmhub-otel 2>&1 | grep -E 'device_events|incidents_opened|notifications_'
```

## Deploy to Azure

`deploy/azure` contains the Bicep templates for the whole platform on Azure Container Apps: registry,
PostgreSQL flexible server (one database per service), Service Bus topics with dead-lettering, Key Vault
for every connection string, and a shared managed identity that pulls images and reads secrets. The
services read their configuration through `secretRef`, so no connection string appears in the
deployment history.

The console and the portal are deployed as two Static Web Apps. The same bundle serves every
environment: the pipeline writes `/config.json` with that deployment's addresses, and the services take
their CORS allow list from the static site host names in the template.

[docs: deploy/azure/README.md](deploy/azure/README.md) covers the parameters, the manual
`.github/workflows/deploy.yml` run (images, infrastructure, migrations) and the hardening that a
production landing zone would add on top.
## Configuration

Every address, origin and name is read from `appsettings.json` and can be overridden by environment
variables (`Services__ApiBaseAddress=http://api:8080`), so moving a service is a deployment change,
not a rebuild. Nothing in code falls back to a localhost URL: a missing key fails startup with a
message that names it.

| Key | Purpose |
|---|---|
| `ConnectionStrings:AlarmHub`, `:Ingest`, `:Processing`, `:Notifications`, `:Identity` | Per-service databases |
| `ConnectionStrings:ServiceBus` | Emulator or Azure Service Bus; empty means the log publisher is used |
| `Auth:Authority`, `Auth:Audience` | Local issuer or Auth0 tenant |
| `Services:ApiBaseAddress`, `:IngestBaseAddress`, `:ProcessingBaseAddress` | Where each service finds its neighbours |
| `Cors:AllowedOrigins` | Browser origins allowed to call the API and the identity service |
| `ServiceBus:Topic`, `:PublishTopic`, `:Subscription` | Topology names, so a second environment can use its own |
| `Notifications:DefaultRecipient` | Inbox that receives alerts for a site without contacts |
| `Panels:OfflineAfterMinutes`, `Panels:SweepIntervalSeconds` | Liveness thresholds |
| `RateLimit:PermitLimit`, `RateLimit:WindowSeconds` | Per-panel ingestion limit and window; the API reuses the same keys for its per-client limit |
| `Retention:IncidentRetentionDays`, `Retention:SentRetentionDays` | How long closed incidents and sent notifications are kept |
| `Identity:DemoClientSecret`, `Identity:DevPassword` | Development credentials for the seeded clients |
| `OpenTelemetry:Endpoint` | OTLP collector endpoint |

`scripts/dev/get-token.ps1` and the compose file use the same keys, so a local run and a container run
differ only in values.

The two browser applications follow the same rule: `web/console/public/config.json` and
`web/portal/public/config.json` hold the API, processing, notifications and identity addresses. The
bundle is built once and loads the file before the first render, so the same artifacts serve local,
staging and customer deployments. Edit the file after `npm run build` and reload the page — no
rebuild, no code change.

## Migrations

Development applies migrations at startup so `run-local.ps1` works on a clean machine. Production
does not: the schema is a deliberate step that runs before the new image takes traffic, and it has
to be able to fail a pipeline on its own.

```bash
# One service, explicit connection string (what a deploy step runs)
pwsh scripts/db/migrate.ps1 -Service Processing -ConnectionString $env:ALARMHUB_PROCESSING

# All five, in dependency order, reading ALARMHUB_* environment variables
pwsh scripts/db/migrate.ps1 -Service All

# Show the commands without touching a database
pwsh scripts/db/migrate.ps1 -Service All -WhatIf
```

`dotnet ef` is pinned as a local tool (`.config/dotnet-tools.json`), so the runner uses the reviewed
version rather than whatever is installed. The `Migrate databases` workflow (`.github/workflows/migrate.yml`)
wraps the script with a manual dispatch: choose the environment and one service (or all), optionally
as a dry run. Connection strings come from environment secrets, never from repository variables.

`dotnet ef migrations add` also emits an empty `/// <inheritdoc />` on the migration class and on
Up/Down. There is nothing to inherit there, so `scripts/dev/tidy-migrations.ps1` strips those lines;
run it right after scaffolding and commit the result.

## Roadmap

- ✅ React + TypeScript operations console: live queue, timeline, overview, directory, zones, deliveries.
- ✅ Authorization-code flow with PKCE on the identity service; a customer portal UI is still to build.
- ✅ Production deployment applying migrations as a pipeline step (`scripts/db/migrate.ps1` + `migrate.yml`).
- ✅ Azure deployment: Container Apps, Service Bus, Key Vault and metric alerts (`deploy/azure`).
- Next: customer self-service portal (arm/disarm, zone naming), per-tenant branding, and an SLA report export.
