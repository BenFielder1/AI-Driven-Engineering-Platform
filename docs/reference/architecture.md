---
title: Architecture
parent: Reference
nav_order: 3
---

# Architecture

Tevrin's own stack: Next.js 16 (React 19, TypeScript strict) behind a custom Node server, an ASP.NET Core API on .NET 10 with hosted background workers, EF Core 10 on PostgreSQL 18, deployed to Railway and runnable on Docker Desktop Kubernetes. The packs and shared conventions are in [STACK.md](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/STACK.md).

This is separate from the stack catalog, which describes the stacks of the projects Tevrin builds.

```mermaid
flowchart LR
  Browser -->|"http://localhost:8080"| Web["web: Next.js server (Node)"]
  Web -->|"/api (same origin, incl. WebSocket /api/hubs)"| Api["api: ASP.NET Core<br/>endpoints + hosted workers + SignalR"]
  Script["scripts"] -->|"Bearer API token"| Web
  Api --> Db[("PostgreSQL 18<br/>data + job/outbox table")]
  Api --> Vol[/"tevrin-data volume<br/>working copies, Data Protection keys"/]
  Api -.-> LLM["Anthropic / OpenAI / Ollama"]
  Api -.-> GH["GitHub / GitLab / Bitbucket (Git, API)"]
  Api -.-> Pl["Deployment platforms and Supabase APIs"]
  Api -.-> Out["SMTP, Slack, Teams, webhooks"]
  Mig["db-migrate Job (EF bundle)"] --> Db
```

## How it fits together

- The `api` process runs the endpoints and the background workers. Workers claim jobs from a PostgreSQL table with `FOR UPDATE SKIP LOCKED`. There is no Redis or message broker (SPEC D1).
- State changes and their follow-up jobs are written in one transaction (outbox).
- Live updates use one SignalR hub, so run a single `api` replica.
- The frontend calls the API only through the generated client, at same-origin `/api`. The web server (`frontend/server.ts`, a custom Node server around Next.js) proxies it, WebSocket upgrades included, to `BACKEND_URL`. It also sets the security headers and CSP nonce, and logs one redacted JSON line per request, except static assets and `/healthz`.
- On Kubernetes, `deploy-local.sh` runs the `db-migrate` Job (an EF Core bundle in the API image) and waits for it before it updates the API and web pods. A failed migration leaves the running version untouched.

## Hosts and services (1.0.0)

1.0.0 splits the backend into three hosts. They run from **one backend image**, and `TEVRIN_HOST` (`api`, `auth` or `consumer`) picks the entry assembly.

```mermaid
flowchart LR
  subgraph clients [Clients]
    B[Browser]
    D[Developer app]
  end

  subgraph public [Public]
    W["web<br/>Next.js server<br/>www.tevrin.dev"]
    AU["auth<br/>Tevrin.Auth · OpenIddict<br/>/connect/token · /connect/register<br/>/.well-known/*"]
    C["consumer-api<br/>Tevrin.ConsumerApi<br/>/v1/*"]
  end

  subgraph private [Private network]
    A["api<br/>Tevrin.Api<br/>/api/* · SignalR hub<br/>job workers · migrations"]
    DB[("PostgreSQL 18<br/>one database<br/>jobs · packs · runs · OpenIddict")]
    V[["/data volume<br/>Data Protection keys<br/>Git working copies"]]
  end

  subgraph ext [External]
    L[LLM providers]
    G[Git hosts and deploy platforms]
    T["Pack HTTP tool hosts<br/>(public HTTPS only)"]
    M["Data source hosts<br/>Polymarket, Alpaca, packs' own"]
  end

  B -->|HTTPS| W
  W -->|"/api + WebSocket"| A
  D -->|"1 · client credentials"| AU
  D -->|"2 · Bearer token, scope pack:slug"| C
  C -.->|JWKS| AU
  AU --> DB
  C -->|"runs, gates, NOTIFY"| DB
  A --> DB
  DB -.->|"LISTEN tevrin_live"| A
  A --- V
  A --> L
  A --> G
  A --> T
  A -->|"data sources (GET)"| M
  A -->|"signed webhooks"| D
```

- `api` stays private. It is the only host with the volume, the job workers and the migration bundle.
- `auth` and `consumer-api` are public, stateless and share the database. They never call `api`, and `api` never calls them.
- A write made by `consumer-api` (a started run, a decided gate) reaches browsers on `api` through PostgreSQL `NOTIFY` on channel `tevrin_live` and `LISTEN`. Ids only. No broker is added.
- Local addresses: dev loop `:5080` (`api`), `:5081` (`auth`), `:5082` (`consumer-api`); Kubernetes `localhost:8080`, `:8081`, `:8082`. See [Auth host](../operations/auth-host.md) and [Consumer host](../operations/consumer-host.md).

### Assemblies

```mermaid
flowchart TB
  subgraph hosts [Hosts]
    API[Tevrin.Api]
    AUTH[Tevrin.Auth]
    CON[Tevrin.ConsumerApi]
  end
  HOSTING[Tevrin.Hosting]
  PLAT["Tevrin.Platform<br/>packs · marketplace · apps · access services"]
  PLATD["Tevrin.Platform.Domain<br/>pure rules of packs, access and apps"]
  PACKS["Tevrin.Packs.Hosting<br/>AddOfficialPacks()"]
  subgraph packs [Official packs]
    P1[Coach] --- P2[Careers] --- P3[Studio] --- P4[Forecasting] --- P5[Markets]
  end
  SDLC[Tevrin.Pack.Sdlc]
  subgraph engine [Engine]
    EAPI[Tevrin.Engine.Api] --> ERT[Tevrin.Engine.Runtime] --> ED[Tevrin.Engine.Domain]
  end
  DOM[Tevrin.Domain]
  INF["Tevrin.Infrastructure<br/>Persistence · Security · Git · LLM · MarketData"]

  API --> HOSTING & PLAT & PACKS & SDLC & EAPI & DOM & INF
  AUTH --> HOSTING & PLAT
  CON --> HOSTING & PLAT & PACKS & EAPI
  PLAT --> PLATD & ERT & INF
  PLATD --> ED
  PACKS --> packs & ERT
  packs --> ED
  SDLC --> ED
  DOM --> ED & SDLC
  INF --> DOM & ERT
```

Rules kept: no `Tevrin.Engine.*` assembly references a product project or a pack, and no pack references another pack or a product project. Added in 1.0.0: `Tevrin.Auth` and `Tevrin.ConsumerApi` don't reference `Tevrin.Api`. `Tevrin.Auth` references no engine or pack project. Both use only the `Persistence` and `Security` namespaces of `Tevrin.Infrastructure`, and neither uses Data Protection. `Tevrin.Api` maps no `/v1` or `/connect` route. Architecture tests check each.

### Onboarding and a run

```mermaid
sequenceDiagram
  autonumber
  actor Dev as Developer
  participant Web as Tevrin web + api
  participant Auth as auth
  participant Api as consumer-api
  participant Eng as api job workers
  participant App as Developer app

  Dev->>Web: Register app
  Web-->>Dev: client_id + client_secret (once)
  Dev->>Web: Request access to workflow acme-triage
  Web-->>Dev: Granted: scope pack:acme-triage
  App->>Auth: POST /connect/token (client credentials, scope)
  Auth-->>App: access_token (JWT, 30 min)
  App->>Api: POST /v1/workflows/acme-triage/runs
  Api-->>App: 201 run
  Eng->>Eng: Run stages (app owner's LLM key, pack's tools)
  Eng-->>App: webhook gate.pending (signed)
  App->>Api: POST /v1/runs/{id}/gates/{gateId}/approve
  Eng-->>App: webhook run.completed
  App->>Api: GET /v1/runs/{id}/artifacts
  Dev->>Web: Watch the same run under Apps → Runs
```

The developer registers an app, requests access to a workflow, and gets a token from `auth`. The app starts a run at `consumer-api`. `api`'s job workers run the stages with the app owner's LLM key and the pack's tools, and send signed webhooks. The app approves a gate and reads the artefacts through `consumer-api`. The owner watches the same run under **Apps** in Tevrin. See [Integrate a workflow](../guides/integrate-a-workflow.md).

## Packs, apps and projects

- A pack is a set of pipelines with its agents, artefact templates, tools, rules and flows. Official packs ship in assemblies. User packs are stored in the database and compile to engine definitions on the server. Business rules for them live in the pure `Tevrin.Engine.Domain` and `Tevrin.Platform.Domain`.
- A project has a kind. `sdlc` is the software lifecycle. `engine` runs one pack's pipelines. `app` is a hidden **workspace** for one `(app, pack, subject)`, so the engine's project scoping isolates each subject with no query changes.
- Every published pack version has a content hash. A run pins the version it started with.
- The contract for apps is a second committed document, `backend/openapi/consumer-api.json`, with a reference generated from it ([Consumer API](consumer-api.md)).

## Business rules and the contract

Business rules live in `Tevrin.Domain` (the software lifecycle), `Tevrin.Engine.Domain` and `Tevrin.Platform.Domain`: pure, unit-tested, with no EF or ASP.NET. Endpoints stay thin. Project lifecycle changes go only through the domain state machine. Artifacts are immutable once locked. LLM calls sit behind one provider abstraction and are faked in tests.

The contract flows one way. The backend build writes `backend/openapi/api.json` (and `consumer-api.json` for the consumer host), then `npm run gen:api` writes `frontend/src/api/generated/`. Never hand-edit either. See [API and contract](api-and-contract.md).

## Stack catalog and origin model

Merge and deployment polls are self-deferring jobs in the same table, so a restart resumes them. The stack catalog (`Tevrin.Infrastructure/Agents/Stack`: `catalog.json`, `packs/`, `agents/`, `core/`) is content-hashed, and each release version pins the composition and catalog version it was built with.

- The Domain owns the compatibility rules. `POST /api/stack/options` and `/validate` serve the wizard, Settings and the API.
- The origin model says how the browser reaches the backend: `same-origin`, `proxy` or `cross-origin`. The options depend on the chosen frontend, backend and hosts.

## Migrations

- Schema changes are EF Core migrations. Never edit a committed migration.
- Tevrin's own migrations run as an EF bundle: in the `db-migrate` Job on Kubernetes, or as the pre-deploy command on Railway.
- For projects Tevrin builds, Tevrin itself runs only Supabase BaaS migrations, just before the merge. For ORM stacks, the platform runs the data pack's migrate command (pre-deploy, container start, or the production build when `AIDE_RUN_MIGRATIONS=true`).

## Internal names

The product is called Tevrin. 0.8.0 renamed the projects, namespaces, config keys, cookie, API tokens (`tevrin_pat_`), webhook headers, images and Kubernetes and Railway resources. 0.9.0 stopped reading the old names: only `tevrin_pat_` tokens authenticate, only `X-Tevrin-*` headers are sent, and an old config name set without its new name stops the API at startup with a message naming both. See [Upgrading to 0.9.0](../operations/upgrading-to-0.9.0.md). Kept: `AIDE_RUN_MIGRATIONS`, the Data Protection application name `aide`, the dev-loop database and user `aide`, the old preview domain `aide.benfielder.com` (preview moved to `tevrin.benfielder.com` in 1.0.0) and the seed admin `admin@aide.local`. See [Rename to Tevrin](../operations/rename-to-tevrin.md).
