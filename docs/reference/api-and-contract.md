---
title: API and contract
parent: Reference
nav_order: 2
---

# API and contract

## Three hosts, three contracts

Since 1.0.0 the backend runs as three hosts from one image. Each has its own wire format.

| Host | Used by | Contract | Format |
| --- | --- | --- | --- |
| `api` (`/api/*`) | The Tevrin web app, and scripts with a personal access token | `backend/openapi/api.json`, generated and committed. It makes the frontend client | JSON, with RFC 9457 problem details and an `errorCode` |
| `consumer-api` (`/v1/*`) | Developer apps, with a Bearer access token | `backend/openapi/consumer-api.json`, generated and committed. The [Consumer API](consumer-api.md) reference is generated from it | JSON, with the same problem details |
| `auth` (`/connect/*`, `/.well-known/*`, `/account/*`) | Developer apps, and the web app's sign-in | No committed contract. It follows the OAuth and RFC 7591 wire formats: see [OAuth and registration](oauth.md) | OAuth errors (`error`, `error_description`), and HTML for the `/account` pages |

The web app's sign-in routes in `api` are `GET /api/auth/signin`, `GET /api/auth/oidc/callback` and `POST /api/auth/logout` (200 with `{ endSessionUrl }`). `POST /api/auth/login` and `POST /api/auth/register` were removed in 1.0.0, a recorded breaking change. See [Architecture](architecture.md#web-sign-in).

## The contract

`backend/openapi/api.json` is the API contract. It is generated, committed and never hand-edited. `consumer-api.json` is generated the same way, by `dotnet build backend/src/Tevrin.ConsumerApi`.

```mermaid
flowchart LR
  B["dotnet build src/Tevrin.Api"] --> J["backend/openapi/api.json"]
  J --> G["npm run gen:api"]
  G --> C["frontend/src/api/generated/"]
```

- The frontend calls the backend only through the generated client (`openapi-typescript` and `openapi-fetch`), at same-origin `/api`. No hard-coded hosts.
- API changes are additive unless the spec records a breaking-change decision.
- CI fails if the contract or the client differ from what the code generates (`scripts/ci/check-generated.sh`).

## Conventions

| Topic | Rule |
| --- | --- |
| Prefix | Routes live under `/api`, including the SignalR hub at `/api/hubs/` |
| Health | `/api/health/live` and `/api/health/ready`. Ready fails while migrations are pending |
| Errors | RFC 9457 problem details with an `errorCode` extension. See [Error codes](error-codes.md) |
| Auth | A session cookie (`tevrin.auth`, set after signing in on the auth host) with an antiforgery token header for browsers, or a bearer API token (`tevrin_pat_...`; tokens with the old prefix stopped working in 0.9.0) for scripts and the API |
| Concurrency | Edited aggregates carry a version, and a stale write returns 409 `CONFLICT` |
| IDs and times | UUID v7 keys, UTC timestamps |
| Stack options | `POST /api/stack/options` and `/validate` return compatibility answers computed in the backend |

## Create an API token

Open **Settings → API tokens** (`/settings/tokens`) in the app and create a token. It is shown once. Send it as a bearer token (`Authorization: Bearer tevrin_pat_...`) from scripts. The command-line tool that used it is retired: see [Retired CLI](retired-cli.md).
