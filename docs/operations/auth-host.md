---
title: Auth host
parent: Operations
nav_order: 12
---

# The auth host

The auth host (`auth`, 1.0.0) issues access tokens to developer apps and registers apps. It is `Tevrin.Auth`, built on OpenIddict, and it runs from the same image as `api` with `TEVRIN_HOST=auth`. It is public, stateless and shares the one database. It never calls `api`, and `api` never calls it. The web app keeps its cookie sign-in: the auth host serves apps only. The endpoints, claims and limits are in [OAuth and registration](../reference/oauth.md).

| | Local dev loop | Docker Desktop Kubernetes | Railway `preview` | Railway `production` |
| --- | --- | --- | --- | --- |
| Address | `http://localhost:5081` | `http://localhost:8081` | `https://auth.tevrin.benfielder.com` | `https://auth.tevrin.dev` |
| Keys | Ephemeral: tokens stop validating when the process restarts | A local certificate pair made by `deploy-local.sh` | Certificates set by hand | Certificates set by hand |

## What it needs

| Setting | Why |
| --- | --- |
| `Auth__Issuer` | The issuer, trailing slash included. Fixed, never inferred from the request. The smoke test requires the discovery `issuer` to equal it |
| `Auth__ConsumerAudience` | The `aud` of every token: the consumer API's URL |
| Signing and encryption certificates | Two RSA certificates per environment as base64 PFX and password. In Production the host refuses to start without them, with one log line naming the missing setting |
| `ConnectionStrings__Tevrin` | The shared database |

See [Configuration](../reference/configuration.md#auth-host-consumer-host-and-apps-100) for every key.

## Certificates and rotation

Making a pair, setting it on Railway, rotating it with an overlap, and replacing a leaked key are in [Auth certificates](auth-certificates.md). In short:

1. Make two certificates per environment with the OpenSSL commands there.
2. Set them on `auth` only, with `railway variable set … --stdin`.
3. Before a certificate expires, add the new one as index `1`, deploy, wait an hour, then move it to index `0` and delete index `1`. The JWKS lists every listed signing certificate, so tokens from either validate during the overlap.

## Turn it on

`auth` is declared in `.railway/railway.ts` only when `TEVRIN_AUTH_ENABLED=true`, and the deploy workflow passes the GitHub environment variable `AUTH_ENABLED`. Until it is `true` in an environment, deploys there skip `auth`. The one-time steps (create the service, set the variables, add the domain, set `AUTH_ENABLED`) are step 8 of [`deploy/railway/README.md`](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/deploy/railway/README.md). The deploy order is `api`, `auth`, `web`, then `consumer-api`. After it deploys, the smoke test checks that `auth` has a public domain, `api` has none, and the discovery document's `issuer` matches.

## Health, logs and limits

- Health: `/health/live` and `/health/ready`. Railway checks `/health/ready`.
- Logs are JSON, and no log line contains a client secret or an initial access token. Failed client authentication writes an audit event.
- Token requests are limited to 30 a minute per IP and per client. Registrations are limited to 10 an hour per IP and per initial access token. A limited request gets 429 with `Retry-After`.
- A daily service deletes OpenIddict tokens older than 14 days.
- Local logs: `kubectl --context docker-desktop -n tevrin logs deploy/auth`.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| The host exits at start-up naming `Auth:Issuer`, `Auth:ConsumerAudience` or a certificate setting | A required value is missing, `http` in Production, or the PFX or password is wrong. Fix the variable |
| Apps get `invalid_client` | A wrong or rotated secret, or the app is disabled. The secret is shown only once: rotate it on the app's page |
| Apps get `invalid_scope` | The app has no active access to that pack, or the pack doesn't exist. The two look the same on purpose |
| The consumer API answers 401 to a good token | `Auth__Issuer` or `Auth__ConsumerAudience` differ between `auth` and `consumer-api`, trailing slash included |
