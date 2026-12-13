---
title: Upgrading to 1.0.0
parent: Operations
nav_order: 10
---

# Upgrading to 1.0.0

1.0.0 turns the pipeline engine into a product. It adds engine projects, a pack builder, a marketplace, developer apps, an auth host and a consumer API. It also renames SDLC projects **build projects**, moves them from `/projects` to `/build`, and moves web sign-in to the auth host. Read this before you deploy. It lists what changes for an instance that already runs 0.9.0 (SPEC FR-435, FR-444, FR-447, FR-506).

## Before you upgrade

An instance must have run 0.9.0 at least once before it upgrades to 1.0.0. Version 1.0.0 removes the one-off data backfills from earlier versions. Skipping 0.9.0 can leave old data unfilled.

Take a database backup first (see Railway's [Backups](railway.md)). The migrations are additive, and the run move below changes where existing rows point.

## Breaking changes in 1.0.0

| What | What to do |
| --- | --- |
| The start-up backfills are removed: the LLM credential last-4 backfill and the pipeline-run backfill for projects from before 0.7.0 | Run 0.9.0 once first. Both Railway environments have already run them |
| The SDLC **Pipeline tab** is removed, with the routes `/build/{id}/pipeline` and `/build/{id}/pipeline/replay` (and the old `/projects/…` addresses, which redirect there). They now show the not-found page | Use the project's Overview for the lifecycle. Use an engine project's **Runs** page for pack runs. Update any bookmarks |
| Runs of the coach, careers, studio, forecasting and markets packs move out of SDLC projects into new engine projects | See "The move of runs" below. API clients that start or read those runs must use the new project ids |
| The official packs that now use rules have new definitions: `job-application`, `content-studio`, `forecast` and `market-research` are version 2, and `impulse-coach` is version 2 | Nothing. Runs started on the 0.9.0 definitions keep running, because the old guard and handler names resolve through aliases |
| `GET /api/projects` returns SDLC projects only. Engine projects are listed with `?kind=engine`, and app workspaces are never listed | Update clients that listed every project |

| Everyone signs in once more. Password sign-in and account creation move to the auth host, and the web app's session is a new cookie flow | Tell people. They select **Sign in**, which goes to `auth`, and use the same email and password. Nothing is lost, and their accounts, API tokens and Git-host links are unchanged |
| `POST /api/auth/login` and `POST /api/auth/register` are removed (they answer 404), and `POST /api/auth/logout` returns 200 with `{ endSessionUrl }` instead of 204 | Update scripts that signed in with a password. Use a personal access token (`tevrin_pat_...`) instead |
| The app's SDLC pages move from `/projects…` to `/build…`. The old addresses redirect (308) and keep the query string, so bookmarks, emails and pull request links still work | Nothing. Update bookmarks when convenient. `/api/projects…` is unchanged |
| `auth` must be live before the deploy, and every environment needs the web client's variables | See "Sign-in moves to the auth host" below |

API changes are otherwise additive. `/api` keeps its meaning, and the consumer API at `/v1` is new.

## The move of runs

A one-off job and a migration run at start-up. For each SDLC project that has runs, schedules, webhooks, project artefacts or feedback of an official pack, Tevrin creates an engine project named `"<project name> · <pack title>"`, for example "Impulse · Impulse coaching". It copies the members and roles, the LLM settings and the notification settings. Then it points the pack's data at the new project: runs, stages, artefacts, gates, agent runs, outcomes, jobs, schedules, webhooks and their deliveries, and agent feedback.

- Ids don't change. Run ids, artefact ids, webhook ids and secrets, and schedule ids are kept, so **webhook URLs keep working**.
- Active and paused runs keep their state, and queued jobs carry the new project id.
- The SDLC project keeps only its lifecycle run. Its Overview shows a dismissible notice that links to the new engine projects.
- The job is idempotent. Each move is recorded in `engine_project_moves`, and running it again changes nothing.

After the first start, check the new engine projects under **Engine projects**.

## Sign-in moves to the auth host

From 1.0.0 the web app signs people in only through the auth host. A deploy of 1.0.0 to an environment with no working `auth` leaves nobody able to sign in. Do these steps first, in each environment:

1. Bring up `auth` (README step 8): its domain, certificates, `Auth__Issuer` and `AUTH_ENABLED=true`. The deploy workflow stops before it uploads anything when `AUTH_ENABLED` isn't `true`.
2. Make the web client secret: `openssl rand -hex 32`, a different value per environment. On Railway, set it as the shared variable `TEVRIN_WEB_CLIENT_SECRET`. Locally, `deploy-local.sh` writes it into `secrets.env`.
3. Set the new variables, below. On Railway that is `TEVRIN_WEB_CLIENT_SECRET` (README step 8a.1), `Auth__Issuer` on `api` (8a.2), and `railway config apply` (8a.3). On Kubernetes the overlay already holds them.
4. Deploy. `api` starts first (it migrates), then `auth`, then `web`.
5. Open the app and sign in. People sign in once more, because the session cookie is replaced by the new flow.

The Git-host OAuth apps (GitHub, GitLab, Bitbucket) keep their callback URLs, because those flows still finish on the web domain. See [Auth host](auth-host.md) for the client, the key ring and the sign-in pages.

## New services

| Service | Purpose | Turn on |
| --- | --- | --- |
| `auth` | Issues access tokens, registers apps | [Auth host](auth-host.md), step 8 of the Railway README, and `AUTH_ENABLED=true` |
| `consumer-api` | The `/v1` API for apps | [Consumer host](consumer-host.md), step 10, and `CONSUMER_ENABLED=true` |

Both run from the same image as `api`, with `TEVRIN_HOST` set. They have no volume. `api` stays private and keeps the volume, the job workers and the migrations. Each service adds one always-on container per environment, so check your Railway plan first.

On the local cluster, `deploy-local.sh` deploys both, generates a local certificate pair for `auth` and serves them on `localhost:8081` and `localhost:8082`.

`auth` is required: without it the web app can't sign in. `consumer-api` is optional until you set `CONSUMER_ENABLED`. Without it, apps can't call the consumer API.

## New variables

The full list, with where each is set, is in [Configuration](../reference/configuration.md#auth-host-consumer-host-and-apps-100) and in `deploy/railway/variables.md`.

| Variable | On | Notes |
| --- | --- | --- |
| `TEVRIN_HOST` | `auth`, `consumer-api` | `auth` or `consumer`. Unset means `api` |
| `Auth__Issuer`, `Auth__ConsumerAudience` | `auth`, `consumer-api` | Equal on both, trailing slashes included |
| `Auth__SigningCertificates__0__Pfx` and `__Password`, `Auth__EncryptionCertificates__0__…` | `auth` only | Secrets. Make them with [Auth certificates](auth-certificates.md) |
| `App__AuthBaseUrl`, `App__ConsumerBaseUrl` | `api` | The public URLs the Apps page shows. No trailing slash |
| `Consumer__Limits__*`, `Auth__RateLimits__*`, `Auth__EmailVerification__MaxPerDay` | as listed | Optional. Defaults are fine |
| `Auth__WebClient__ClientSecret` | `api`, `auth` | Secret. The same value on both. On Railway both reference the shared variable `TEVRIN_WEB_CLIENT_SECRET` |
| `Auth__WebClient__RedirectUris__0`, `Auth__WebClient__PostLogoutRedirectUris__0` | `auth` | On Railway, IaC references to `api`'s `App__PublicBaseUrl`. Nothing to set |
| `Auth__Issuer` | `api` | Equal to `auth`'s, trailing slash included. Required in Production |
| `Auth__MetadataAddress` | `api` | Optional. Leave unset on Railway. Set only on Docker Desktop |
| `AUTH_ENABLED` (must be `true`), `CONSUMER_ENABLED`, `RAILWAY_CONSUMER_URL` | GitHub environments | Variables, not app settings |

SMTP is needed only for email verification links and invite notices. Without it, private packs still work for accounts verified through GitHub, GitLab or Bitbucket, or by an admin.

## New domains

| Environment | `auth` | `consumer-api` | `web` |
| --- | --- | --- | --- |
| `production` | `auth.tevrin.dev` | `api.tevrin.dev` | `www.tevrin.dev` (unchanged) |
| `preview` | `auth.tevrin.benfielder.com` | `api.tevrin.benfielder.com` | `tevrin.benfielder.com` (was `aide.benfielder.com`) |

Add each custom domain and its `CNAME` by hand, as in the Railway README. Preview `web` moves to `tevrin.benfielder.com` in the order given in step 9 (D-1.0.0-55): add the new domain, change `App__PublicBaseUrl` and `RAILWAY_WEB_URL`, update the GitHub App and OAuth callback URLs, deploy, then remove the old domain. Sign-in cookies are host-only, so people sign in again on the new domain. `auth`'s redirect URIs follow `App__PublicBaseUrl` (`deploy/railway/README.md` step 8a.3), so there is nothing to add.

## Database

1.0.0 adds migrations for project kinds, packs and their components, versions, listings and invites, developer apps and access, app workspaces, idempotency keys, webhooks, email verification and the OpenIddict tables (`openiddict_*`). One bundle migrates the one database for every host. `api` runs it as before: the `db-migrate` Job on Kubernetes, and the pre-deploy command on Railway. `auth` and `consumer-api` run no migrations.

## Deploy order

1. Complete "Sign-in moves to the auth host" for `preview`. Merge to `main`. `preview` deploys after CI: `api` first (it migrates), then `auth` and `web`, then `consumer-api`.
2. Check the engine projects, then register an app and call the consumer API (see [Integrate a workflow](../guides/integrate-a-workflow.md)).
3. Publishing a release deploys `production` the same way, after the `production` environment's reviewer approves.

## Rolling back

An older `api` usually runs on the newer schema. The moved runs stay in their engine projects if you go back to 0.9.0, where they are not shown, so roll back only for a serious fault. See Railway's [Rollback](railway.md).
