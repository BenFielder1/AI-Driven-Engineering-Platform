---
title: Auth host
parent: Operations
nav_order: 12
---

# The auth host

The auth host (`auth`, 1.0.0) signs people in to the Tevrin web app, issues access tokens to developer apps, and registers apps. It is `Tevrin.Auth`, built on OpenIddict, and it runs from the same image as `api` with `TEVRIN_HOST=auth`. It is public, has no volume and shares the one database. **It is required wherever `web` runs**, because the web app can't sign in without it. `auth` never calls `api`. `api` calls `auth` only as the OpenID Connect client `tevrin-web`, to read discovery and exchange the sign-in code. The endpoints, claims and limits are in [OAuth and registration](../reference/oauth.md), and the sequence is in [Architecture](../reference/architecture.md#web-sign-in).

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
| `Auth__WebClient__ClientSecret` | The `tevrin-web` client's secret. The same value on `api` and `auth`. Outside Development `auth` exits without it |
| `Auth__WebClient__RedirectUris__0` | The web app's `{App__PublicBaseUrl}/api/auth/oidc/callback`. Matched exactly, and https except on loopback. `auth` exits without a redirect URI |
| `Auth__WebClient__PostLogoutRedirectUris__0` | The web app's home, `{App__PublicBaseUrl}/`. Where `/connect/endsession` may send the browser |

See [Configuration](../reference/configuration.md#auth-host-consumer-host-and-apps-100) for every key.

## The web client and its secret

At every start-up, under a database lock (several replicas may start at once), `auth` creates or updates one OpenIddict application from configuration: `tevrin-web`. It is confidential, has no consent screen (first party), requires PKCE, and may use only the authorization code flow. The id `tevrin-web` is reserved, and so is any id starting `app_`.

| Environment | How the secret is set |
| --- | --- |
| Dev loop | `dotnet user-secrets set "Auth:WebClient:ClientSecret" "$s"` on both `Tevrin.Api` and `Tevrin.Auth`. See [Dev loop](../getting-started/dev-loop.md). Without it `auth` logs a warning, doesn't register the client, and sign-in fails |
| Kubernetes | `Auth__WebClient__ClientSecret` in `secrets.env`, which `deploy-local.sh` generates when it is missing |
| Railway | The shared variable `TEVRIN_WEB_CLIENT_SECRET` in each environment, which `api` and `auth` both reference. You set it by hand once per environment: `openssl rand -hex 32`, a different value for each environment |

**Rotate the secret.** Set the new value (a new shared variable on Railway, or a new line in `secrets.env`), then redeploy `api` and `auth`. `auth` writes the new secret into the client at start-up. Sign-ins that are in progress during the switch fail and can be started again. People who are signed in stay signed in, because their web session is a cookie.

## The key ring

`auth` has its own Data Protection key ring, for its session cookie (`tevrin.idp`) and its antiforgery tokens only. The keys are in the database table `auth_data_protection_keys`, under the application name `tevrin-auth`. Outside Development they are encrypted at rest with the first `Auth__EncryptionCertificates` certificate, and any listed certificate can decrypt them. Because the keys are in the database, an `auth` restart or a second replica keeps open sessions valid. `api`'s key ring, on its volume, is separate and unchanged.

## Sign-in pages

`auth` serves server-rendered pages under `/account` that need no JavaScript:

| Page | Path |
| --- | --- |
| Sign in (email, password, and a button for each Git host that is on) | `/account/signin` |
| Create an account | `/account/register` |
| Signed out | `/account/signedout` |
| Error | `/account/error` |
| Git-host hand-off and linking | `/account/external` |

The first account created becomes Admin. A password needs 8 or more characters with a letter and a digit. Ten wrong passwords lock the account for 5 minutes. Sign-ins and account creations are limited to 5 a minute per IP. The Git-host buttons come from the settings that `api` writes when it starts and when an admin changes a Git host's sign-in settings. The pages' content security policy allows forms to post only to `auth` and the web app.

## Git-host sign-in and tickets

GitHub, GitLab and Bitbucket sign-in still finish in `api`, with the same OAuth apps and callback URLs. `api` hands the result to `auth` with a **sign-in ticket**: a single-use value, valid for 60 seconds, stored only as a hash in the database. `auth` redeems it on `/account/external` and signs the person in. The ticket is bound to a cookie that `auth` set in the same browser, so a ticket made in another browser is refused.

If a Git-host email matches an account that isn't linked yet, `auth` asks for that account's password before it links the host. Three wrong passwords burn the ticket. A daily service on `auth` deletes tickets more than a day old, and tokens older than 14 days.

| Error shown | Cause |
| --- | --- |
| "This sign-in link has already been used. Sign in again." | The ticket was redeemed once already |
| "This sign-in link has expired. Sign in again." | More than 60 seconds passed |
| "We couldn't finish signing you in. Sign in again." | The ticket is unknown, or the browser's binding cookie is missing or different |

## Certificates and rotation

Making a pair, setting it on Railway, rotating it with an overlap, and replacing a leaked key are in [Auth certificates](auth-certificates.md). In short:

1. Make two certificates per environment with the OpenSSL commands there.
2. Set them on `auth` only, with `railway variable set … --stdin`.
3. Before a certificate expires, add the new one as index `1`, deploy, wait an hour, then move it to index `0` and delete index `1`. The JWKS lists every listed signing certificate, so tokens from either validate during the overlap.

## Turn it on

`auth` is declared in `.railway/railway.ts` when `TEVRIN_AUTH_ENABLED=true`, and the deploy workflow passes the GitHub environment variable `AUTH_ENABLED`. Since 1.0.0 `AUTH_ENABLED` must be `true`: `deploy.yml` refuses to deploy an environment where it isn't, before it uploads anything. The one-time steps (create the service, set the variables, add the domain, set `AUTH_ENABLED`) are step 8 of [`deploy/railway/README.md`](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/deploy/railway/README.md). The deploy order is `api`, `auth`, `web`, then `consumer-api`. After it deploys, the smoke test checks that `auth` has a public domain, `api` has none, and the discovery document's `issuer` matches.

## Health, logs and limits

- Health: `/health/live` and `/health/ready`. Railway checks `/health/ready`.
- Logs are JSON, and no log line contains a client secret or an initial access token. Failed client authentication writes an audit event.
- Token requests are limited to 30 a minute per IP and per client. Registrations are limited to 10 an hour per IP and per initial access token. A limited request gets 429 with `Retry-After`.
- A daily service deletes OpenIddict tokens older than 14 days.
- The `tevrin-web` code exchange has its own per-IP limit (600 a minute), because every exchange comes from `api`'s address.
- Local logs: `kubectl --context docker-desktop -n tevrin logs deploy/auth`.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| The host exits at start-up naming `Auth:Issuer`, `Auth:ConsumerAudience` or a certificate setting | A required value is missing, `http` in Production, or the PFX or password is wrong. Fix the variable |
| Apps get `invalid_client` | A wrong or rotated secret, or the app is disabled. The secret is shown only once: rotate it on the app's page |
| Apps get `invalid_scope` | The app has no active access to that pack, or the pack doesn't exist. The two look the same on purpose |
| Sign-in sends the person to `/login?error=SIGN_IN_FAILED` | `api` and `auth` disagree. Check that `Auth__WebClient__ClientSecret` is the same on both, that `auth`'s redirect URI equals `{App__PublicBaseUrl}/api/auth/oidc/callback` exactly, and that `api`'s `Auth__Issuer` equals `auth`'s, trailing slash included. `api` logs the reason, never a token |
| `auth` exits naming the web client secret or redirect URI | The setting is missing, or the redirect URI isn't https outside loopback |
| The consumer API answers 401 to a good token | `Auth__Issuer` or `Auth__ConsumerAudience` differ between `auth` and `consumer-api`, trailing slash included |
