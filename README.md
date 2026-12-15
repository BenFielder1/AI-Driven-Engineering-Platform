<p align="center">
  <img src="docs/1.0.0/brand/tevrin-lockup-light.svg#gh-light-mode-only" alt="Tevrin" width="320">
  <img src="docs/1.0.0/brand/tevrin-lockup-dark.svg#gh-dark-mode-only" alt="Tevrin" width="320">
</p>

# Tevrin

Tevrin coordinates specialised AI agents through a governed software lifecycle: Refinement, Specification, Planning, Execution, Review and Release. It turns an idea into released software with versioned artifacts, approval gates, rollback and a full audit trail, for engineers and project owners who want AI-driven delivery with deterministic state. Source available on GitHub under the [PolyForm Shield License 1.0.0](LICENSE.md). Tevrin was called AIDE before version 0.6.0, and some internal identifiers keep that name.

Documentation: <https://docs.tevrin.dev/>

## Features

- Six-phase lifecycle state machine with strict, advisory or autonomous approval gates.
- Versioned, hash-checked artifacts with diffs, rollback and release versions.
- Specialist agents behind one LLM abstraction: Anthropic, OpenAI, Ollama and a deterministic Fake provider.
- Stepwise code generation, pull or merge requests, review cycles, merge and tag on GitHub, GitLab or Bitbucket.
- Stack composition from a versioned catalog, plus stack inference for existing repos.
- Deployments to Vercel, Netlify, Cloudflare, GitHub Pages, Render and Railway, with managed databases.
- Issue tracker imports from Jira, Linear, GitHub and GitLab.
- Live updates and notifications (in-app, email, Slack, Teams, signed webhooks).
- Engine projects that run official packs (coaching, job applications, content studio, forecasting, market research) or packs you build yourself, with agents, artefact templates, HTTPS tools, rules, flows and a pipeline canvas (1.0.0).
- A marketplace: publish a pack as a versioned workflow, keep it public or invite-only, and let apps use it (1.0.0).
- Developer apps and an OAuth client-credentials auth host, and a `/v1` consumer API to start runs, follow them, decide gates and read artefacts, with signed webhooks (1.0.0). See [Integrate a workflow](docs/guides/integrate-a-workflow.md) and the sample in [`examples/consumer-app`](examples/consumer-app/README.md).

## Stack

Tevrin's own stack. [`STACK.md`](STACK.md) holds the packs and shared conventions.

| Layer | Summary |
| --- | --- |
| Frontend | Next.js 16 App Router, React 19, TypeScript strict, TanStack Query, Tailwind 4, Vitest and Playwright. A custom Node server serves it and proxies `/api` |
| Backend | ASP.NET Core on .NET 10, minimal APIs, hosted background workers, xUnit v3 |
| Data | EF Core 10 on PostgreSQL 18. EF owns the migrations |
| VCS / CI | Git on GitHub, with GitHub Actions |
| Deploy | Railway `preview` and `production`, defined in `.railway/railway.ts` and deployed by GitHub Actions |
| Local | Docker Desktop Kubernetes with Kustomize at http://localhost:8080 |
| Docs | Jekyll with the just-the-docs theme, published to GitHub Pages |

## Architecture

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

- Three hosts run from one backend image (`TEVRIN_HOST`): `api` (private: endpoints, workers, migrations), `auth` (OAuth tokens and app registration) and `consumer-api` (`/v1` for apps). `auth` and `consumer-api` are public and stateless. Workers claim jobs from a PostgreSQL table. There is no Redis or broker.
- The frontend calls the API only through the generated client, at same-origin `/api`. The web server proxies it, WebSockets included.
- Business rules live in `Tevrin.Domain`, `Tevrin.Engine.Domain` and `Tevrin.Platform.Domain`: pure and unit-tested. Endpoints stay thin.
- The contract flows one way: the backend build writes `backend/openapi/api.json`, then `npm run gen:api` writes the client. The consumer API has its own contract, `backend/openapi/consumer-api.json`, and `node scripts/gen-consumer-api-docs.mjs` writes its reference. Never hand-edit any of them.
- Schema changes are EF Core migrations, run by a bundle before the new version starts.
- 0.8.0 renamed the internal identifiers to Tevrin (projects, config, cookie, `tevrin_pat_` tokens, images, namespace). 0.9.0 removed the old names, except those held in stored data (see [Upgrading to 0.9.0](docs/operations/upgrading-to-0.9.0.md)). Kept: `AIDE_RUN_MIGRATIONS`, the Data Protection application name `aide`, the dev-loop database and user `aide`, the old preview domain `aide.benfielder.com` and the seed admin `admin@aide.local`. See [Rename to Tevrin](docs/operations/rename-to-tevrin.md).

## Repo layout

```
backend/    src/Tevrin.Api, Tevrin.Auth, Tevrin.ConsumerApi, Tevrin.Domain, Tevrin.Engine.*, Tevrin.Platform*, Tevrin.Pack.* · tests/ · openapi/*.json (generated)
frontend/   src/app, src/features, src/api/generated (generated) · server.ts · e2e/
deploy/     k8s/ (Kustomize) · scripts/ · railway/ (ops docs)
.railway/   Railway infrastructure as code
.github/    workflows: ci.yml, deploy.yml, docs.yml
docs/       the docs site, and the specs of each version in docs/0.1.0 to docs/1.0.0
examples/   consumer-app: a sample app for the consumer API
STACK.md · CLAUDE.md
```

## Deployment

**Railway.** One project with `preview` and `production` environments, each with a public `web`, a private `api`, its own Postgres 18, and (once turned on) a public `auth` and `consumer-api`. GitHub Actions deploys `preview` after green CI on `main`, and `production` when a release is published or on manual dispatch. See [Railway](docs/operations/railway.md).

**Local Kubernetes.** `./deploy/scripts/deploy-local.sh` builds the images and runs the full app on the Docker Desktop cluster at http://localhost:8080, with `auth` on :8081 and `consumer-api` on :8082. See [Local Kubernetes](docs/operations/local-kubernetes.md). To develop, start with the [dev loop](docs/getting-started/dev-loop.md).

## Documentation

| Section | What is in it |
| --- | --- |
| [Overview](docs/index.md) | What Tevrin is and where to start |
| [Getting started](docs/getting-started/index.md) | Prerequisites, dev loop, your first project |
| [Guides](docs/guides/index.md) | Tevrin Engine (building, publishing and integrating a pack), Tevrin Build (Git hosts, trackers, stacks, deployments), and the shared LLM providers and notifications |
| [Official packs](docs/packs/index.md) | The five ready-made workflows: Impulse coaching, job applications, content studio, forecasting desk and market research desk |
| [Operations](docs/operations/index.md) | Local Kubernetes, Railway, the auth and consumer hosts, upgrading to 1.0.0, CI |
| [Reference](docs/reference/index.md) | Configuration, API, consumer API, OAuth, architecture, testing, error codes, repo layout, the retired CLI |
| [History](docs/history/index.md) | Specs and build logs for versions 0.1.0 to 1.0.0 |
| [Brand](docs/brand.md) | Logo files, colours, usage rules |

The spec is the source of truth for behaviour: the latest is [`docs/1.0.0/SPEC.md`](docs/1.0.0/SPEC.md), with its build log in [`docs/1.0.0/PROGRESS.md`](docs/1.0.0/PROGRESS.md), and a version in development has a root `SPEC.md` and `PROGRESS.md`. [`CLAUDE.md`](CLAUDE.md) holds the conventions.

## Licence

Tevrin is source available under the [PolyForm Shield License 1.0.0](LICENSE.md). You may use, modify and self-host it for any purpose, including at work, except providing a product that competes with Tevrin, such as selling it or offering it as a hosted service. Keep [`LICENSE.md`](LICENSE.md), including its `Required Notice` line, with any copy you share.

Tevrin is the work of one author: pull requests aren't accepted. Bug reports and questions are welcome in [GitHub issues](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/issues).

The Tevrin name and logo aren't covered by the licence. You may keep them in a copy you run yourself, modified or not, and say your work is based on Tevrin. Don't use them to name or brand a product or service you offer to others, or in a way that suggests it's Tevrin or endorsed by Ben Fielder.

Copyright 2026 Ben Fielder ([benfielder.com](https://benfielder.com)).
