---
title: Consumer host
parent: Operations
nav_order: 13
---

# The consumer host

The consumer host (`consumer-api`, 1.0.0) serves `/v1/*` to developer apps. It is `Tevrin.ConsumerApi`, from the same image as `api` with `TEVRIN_HOST=consumer`. It is public and stateless, and it shares the database. It validates the access tokens the [auth host](auth-host.md) issues, locally, and accepts nothing else: no cookie and no personal access token. The routes are in the [Consumer API](../reference/consumer-api.md) reference, and the app developer's view is in [Integrate a workflow](../guides/integrate-a-workflow.md).

It has no volume and runs **no job worker**. It writes runs and gate decisions to the database. `api` runs the jobs, and sends the signed webhooks. A change made by the consumer host reaches browsers connected to `api` through PostgreSQL `NOTIFY` on the channel `tevrin_live` (ids only). No broker is added.

| | Local dev loop | Docker Desktop Kubernetes | Railway `preview` | Railway `production` |
| --- | --- | --- | --- | --- |
| Address | `http://localhost:5082` | `http://localhost:8082` | `https://api.tevrin.benfielder.com` | `https://api.tevrin.dev` |

On Railway the `api` service stays private. The public name `api.…` belongs to `consumer-api`.

## What it needs

| Setting | Why |
| --- | --- |
| `Auth__Issuer`, `Auth__ConsumerAudience` | Exactly the auth host's values, trailing slashes included. A token with another `iss` or `aud` gets 401. In Production the host exits 1 at start-up, naming the setting, when either is missing or `http` |
| `Auth__MetadataAddress` | Where it reads the discovery document and keys. Leave it unset on Railway, so it uses the issuer's public https URL. On the local cluster it is `http://auth:8081/.well-known/openid-configuration` |
| `Consumer__Limits__*` | Optional. 120 requests a minute per app, 10 active runs, 1,000 run starts a day and 10,000 workspaces per pack |
| `Llm__Providers__Ollama__Enabled`, `Llm__Providers__Fake__Enabled` | The same as on `api`. A run bound to a provider turned off here is refused |
| `ConnectionStrings__Tevrin` | The shared database |

The keys are cached and refreshed when a token carries an unknown key id. After an auth certificate rotation, new tokens validate without a restart.

## Turn it on

`consumer-api` is declared only when `TEVRIN_CONSUMER_ENABLED=true`, and the deploy workflow passes the GitHub environment variable `CONSUMER_ENABLED`. Turn `auth` on first: without it no app can get a token. The one-time steps are step 10 of [`deploy/railway/README.md`](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/deploy/railway/README.md): create the service, set `Auth__Issuer` and `Auth__ConsumerAudience`, add the custom domain and its `CNAME`, then set `CONSUMER_ENABLED=true` and `RAILWAY_CONSUMER_URL`. Also set `App__ConsumerBaseUrl` on `api`, which the Apps page shows in snippets.

Locally, `deploy-local.sh` deploys it with the rest, and `smoke.sh` runs `smoke-consumer.sh`.

## Smoke test

Every deploy checks health and that `GET /v1/workflows` without a token is 401 with `WWW-Authenticate: Bearer`. On `preview` it can also run the full quick start (token, list, describe, start a run, read it). That starts a real run with the app owner's LLM keys, so it runs only when `SMOKE_CONSUMER_CLIENT_ID`, `SMOKE_CONSUMER_CLIENT_SECRET` and `SMOKE_CONSUMER_SLUG` are set in the `preview` GitHub environment. Register a smoke app on preview, give it access to a small pack, and set those values.

```bash
bash deploy/scripts/smoke-consumer.sh https://api.tevrin.benfielder.com
```

## Health, logs and limits

- Health: `/health/live`, and `/health/ready`, which is ready when the database is reachable and the official definitions have loaded.
- Logs are JSON, with the app's client id on its requests. No token or secret is logged.
- Responses are `Cache-Control: no-store`. Request bodies are capped at 1 MB.
- Local logs: `kubectl --context docker-desktop -n tevrin logs deploy/consumer-api`.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| Every call is 401 | `Auth__Issuer` or `Auth__ConsumerAudience` differ from the auth host's, or the host can't reach the discovery document. Compare the values and check `Auth__MetadataAddress` |
| 403 `ACCESS_REVOKED` for an app that had access | The grant was removed or blocked, the pack was withdrawn, or the owner can no longer see the listing |
| 409 `PROVIDER_NOT_CONFIGURED` | The app has no LLM binding, or the provider is off on this host |
| Runs start and then nothing happens | `api` isn't running its job workers. Check `deploy/api` |
| A browser doesn't update after an app's call | `api` isn't listening for `tevrin_live`. Check its logs and the database connection |
