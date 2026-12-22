# Tevrin

Tevrin (formerly AIDE, the AI-Driven Engineering Framework) coordinates specialised AI agents through a governed software lifecycle — Refinement → Specification → Planning → Execution → Review → Release — turning an idea into released software with versioned artifacts, approval gates, rollback and human oversight. It is for engineers and project owners who want AI-driven delivery with deterministic state and an audit trail.

**`SPEC.md` is the source of truth.** **1.1.0 is being built**: the root [`SPEC.md`](SPEC.md) and `PROGRESS.md` describe it. It ships as ten build PRs and a release PR (SPEC §12); PR 1 is on `build/tevrin-1.1.0-foundations`. The latest released spec is [`docs/1.0.0/SPEC.md`](docs/1.0.0/SPEC.md). Between versions there is no root `SPEC.md`. Read the relevant section before building a feature. If code and spec disagree, flag it rather than silently picking one. Requirement IDs are referenced in commits and PRs.

## Versions

| Version | Spec | Build log | Status |
| --- | --- | --- | --- |
| 0.1.0 | [`docs/0.1.0/SPEC.md`](docs/0.1.0/SPEC.md) | [`docs/0.1.0/PROGRESS.md`](docs/0.1.0/PROGRESS.md) | Built and merged (PR #1). Frozen; never edit except to fix links |
| 0.2.0 | [`docs/0.2.0/SPEC.md`](docs/0.2.0/SPEC.md) | [`docs/0.2.0/PROGRESS.md`](docs/0.2.0/PROGRESS.md) | Built and merged (PR #13). Frozen; never edit except to fix links |
| 0.3.0 | [`docs/0.3.0/SPEC.md`](docs/0.3.0/SPEC.md) | [`docs/0.3.0/PROGRESS.md`](docs/0.3.0/PROGRESS.md) | Built and merged (PR #16, #20, #21, #22, #23). Frozen; never edit except to fix links |
| 0.4.0 | [`docs/0.4.0/SPEC.md`](docs/0.4.0/SPEC.md) | [`docs/0.4.0/PROGRESS.md`](docs/0.4.0/PROGRESS.md) | Built and merged (PR #27). Frozen; never edit except to fix links |
| 0.5.0 | [`docs/0.5.0/SPEC.md`](docs/0.5.0/SPEC.md) | [`docs/0.5.0/PROGRESS.md`](docs/0.5.0/PROGRESS.md) | Built and merged (PR #28). Frozen; never edit except to fix links |
| 0.6.0 | [`docs/0.6.0/SPEC.md`](docs/0.6.0/SPEC.md) | [`docs/0.6.0/PROGRESS.md`](docs/0.6.0/PROGRESS.md) | Built and merged (PR #29, #31, #32, #33, #34 and #37); released as tag `0.6.0`. Rename to Tevrin, brand and design system, Home dashboard, marketing site, docs site, semver releases. Frozen; never edit except to fix links |
| 0.6.1 | [`docs/0.6.1/SPEC.md`](docs/0.6.1/SPEC.md) | [`docs/0.6.1/PROGRESS.md`](docs/0.6.1/PROGRESS.md) | Built and merged (PR #38, #47, #48 and #49); released as tag `0.6.1`. `tevrin/` branch prefix, themed scrollbars, failure-aware review, deployment files in plans, deterministic findings in the plan, a build check before review. Frozen; never edit except to fix links |
| 0.7.0 | [`docs/0.7.0/SPEC.md`](docs/0.7.0/SPEC.md) | [`docs/0.7.0/PROGRESS.md`](docs/0.7.0/PROGRESS.md) | Built and merged (PR #50, #59 and #60); released as tag `0.7.0`. The pipeline engine (`Tevrin.Engine.*`, YAML definitions, run pinning), the SDLC as the first pack on the engine runner, the engine UI, the `tevrin` CLI retired. Frozen; never edit except to fix links |
| 0.8.0 | [`docs/0.8.0/SPEC.md`](docs/0.8.0/SPEC.md) | [`docs/0.8.0/PROGRESS.md`](docs/0.8.0/PROGRESS.md) | Built and merged (PR #66); released as tag `0.8.0`. The rename of the remaining `aide` identifiers, run control and triggers (schedules, signed webhooks), the Impulse coaching pack (`Tevrin.Pack.Coach`), flow, quality, scale and conversation constructs, tool tiers and approvals, and the engine UI for them. Frozen; never edit except to fix links |
| 0.9.0 | [`docs/0.9.0/SPEC.md`](docs/0.9.0/SPEC.md) | [`docs/0.9.0/PROGRESS.md`](docs/0.9.0/PROGRESS.md) | Built and merged (PR #68, #69 and #70); released as tag `0.9.0`. The `aide` fallbacks retired, declared outcomes, the careers (job applications), content studio, forecasting desk and market research desk packs, and read-only market data adapters. Frozen; never edit except to fix links |
| 1.0.0 | [`docs/1.0.0/SPEC.md`](docs/1.0.0/SPEC.md) | [`docs/1.0.0/PROGRESS.md`](docs/1.0.0/PROGRESS.md) | Built and merged (PR #72, #73, #74, #77, #78, #81, #83, #91, #92 and #94); released as tag `1.0.0`. Engine projects and Build projects, the pack builder and canvas, rules and formulas, the marketplace, developer apps, the `auth` and `consumer-api` hosts, web sign-in through the IdP, the new brand and marketing site, and the app UI. Frozen; never edit except to fix links |

- **Version numbers are semver `x.y.z`** (SPEC FR-229, D-V6-24, D-V6-26). The versions first specified as v1–v6 are 0.1.0–0.6.0. A feature version raises the minor number (1.1.0 is being built), a fix-only release the patch number. Use semver everywhere: folders (`docs/<x.y.z>/`), history pages (`docs/history/<x.y.z>.md`), prose, comments, test names and file names. Existing requirement and decision IDs keep their form (`D-V2-11`, `D-V6-n`); from 0.6.1 new decisions are `D-<x.y.z>-n` (e.g. `D-0.6.1-1`, `D-1.0.0-n` for 1.0.0 and `D-1.1.0-n` for 1.1.0). 1.0.0 requirement IDs continue from FR-430, and 1.1.0's from FR-576. The release version lives in `<Version>` in `backend/Directory.Build.props`, `version` in `frontend/package.json` (+ lock) and the newest entry of `frontend/src/features/marketing/content/changelog.ts`; `scripts/ci/check-version.sh` fails CI if they differ. Bump all three when a new version starts.
- The root `SPEC.md` and `PROGRESS.md` always describe the version being built. When a version is done, move both into `docs/<x.y.z>/` and add a row here. Then release it (see Releases).
- **0.6.0 is an increment on 0.5.0 (and 0.1.0–0.4.0):** earlier requirements stay in force unless `SPEC.md` amends them. Requirement IDs continue across versions (0.2.0 starts at FR-53, 0.3.0 at FR-94, 0.4.0 at FR-113, 0.5.0 at FR-163, 0.6.0 at FR-196), and the spec-verifier checks the requirements of 0.1.0–0.6.0.
- **Scaffolding:** 0.2.0, 0.4.0, 0.5.0 and 0.6.0 M0 were baseline checks, and 0.3.0 migrated the frontend in place. Never re-scaffold the repo.
- Version assets (e.g. the logo in `docs/0.2.0/brand/`) live under `docs/<x.y.z>/`.

## Stack

Packs and conventions are recorded in [`STACK.md`](STACK.md). The current stack:

- **Frontend** (`frontend/`): TypeScript (strict), Next.js 16 App Router, React 19, TanStack Query, Tailwind 4, React Hook Form + Zod, Vitest + Testing Library + MSW, Playwright, ESLint (typescript-eslint strict type-checked, plus `@next/eslint-plugin-next`).
  - Pages are client components (SPEC D-V3-2), and routing goes through `src/lib/navigation.ts`.
  - The web server is `frontend/server.ts`, a custom Node server run with Node 24 type stripping. It serves Next, proxies `/api` (including the SignalR WebSockets) to `BACKEND_URL` read at runtime, sets the CSP nonce and security headers, and writes redacted JSON request logs.
- **Backend** (`backend/`): C# / ASP.NET Core (.NET 10), minimal APIs, EF Core 10 (`dotnet-ef`, local tool manifest `backend/dotnet-tools.json`) + PostgreSQL 18 via Npgsql (SPEC D-V5-1) (snake_case naming, history table `__ef_migrations_history`), xUnit v3 on Microsoft.Testing.Platform (opted in via `global.json`), Testcontainers.PostgreSql; JSON console logs, OpenTelemetry (console exporter when `Telemetry:ConsoleExporter=true`, on in Development)
- **Pipeline engine** (0.7.0): `Tevrin.Engine.Domain`, `Tevrin.Engine.Runtime` and `Tevrin.Engine.Api` run pipelines described by YAML definitions; the SDLC is the first pack (its definition and keys in `Tevrin.Domain/Sdlc/` since 1.1.0), followed by the coach (0.8.0) pack and, in 0.9.0, the careers, content studio, forecasting desk and market research desk packs. Since 1.1.0 (FR-579) the five official packs are one project, `Tevrin.Packs`, one folder each (`Packs/<pack id>/`); the loader finds packs by folder, so a new pack is a new folder. Packs make no network calls of their own. Since 1.1.0 (FR-621) the forecasting snapshot and price read Polymarket through rule data sources, which the engine fetches; the built-ins that remain (resolve, the markets price snapshot and grade) read market data through the read-only host adapters (`Tevrin.Infrastructure/MarketData/Polymarket`, `/Alpaca`) behind the engine's `IPredictionMarketSource` and `IPriceHistorySource` (`Tevrin.Engine.Runtime/MarketData`). Definitions load with YamlDotNet 18.1.2 and artifact schemas are checked with JsonSchema.Net **8.0.5** (the last MIT release; stay on 8.x, SPEC D-0.7.0-48). Both are referenced by `Tevrin.Engine.Runtime` only. No `Tevrin.Engine.*` assembly references the product projects (`Tevrin.Api`/`Domain`/`Infrastructure`) or `Tevrin.Packs`, `Tevrin.Packs` references no product project, and no pack folder uses another pack's namespace (architecture tests, FR-582).
- **Background work**: hosted services in `Tevrin.Api` reading a PostgreSQL-backed job/outbox table — no Redis, no message broker (SPEC.md §10 D1)
- **Contract**: `backend/openapi/api.json` (generated, committed) → `frontend/src/api/generated/` (generated with `openapi-typescript` + `openapi-fetch`)
- **Deploy**: Docker images. Local: Kustomize manifests (`deploy/k8s`) on the Docker Desktop Kubernetes cluster (context `docker-desktop`). Remote: Railway `preview` (after green CI on `main`) and `production` (when a GitHub release `x.y.z` is published, or by dispatch), deployed by `.github/workflows/deploy.yml`, defined as code in `.railway/railway.ts`
- **VCS/CI**: Git, GitHub, GitHub Actions. `.github/workflows/docs.yml` builds the docs site (Jekyll, just-the-docs) from `docs/` and publishes it to GitHub Pages at <https://docs.tevrin.dev/> (custom domain, empty `baseurl`)

Router, auth and background-work choices come from SPEC.md; if SPEC.md changes them, update this file.

## Layout

```
backend/
  Tevrin.slnx
  src/Tevrin.Api/             endpoints, DI, auth, ProblemDetails, OpenAPI, hosted background workers
                            Agents/ — SDLC agent job handlers; every SDLC agent runs on the engine runner (`SdlcAgentStageJob` + `SdlcAgentExtension` hooks)
  src/Tevrin.Domain/          pure SDLC rules: SDLC guards and machine adapter (`SdlcMachine`), review, gate and artifact rules, versioning (no EF, no ASP.NET)
                            Sdlc/ — the SDLC pack (1.1.0, FR-581): Definitions/sdlc.pipeline.yaml, key constants (`SdlcAgents`, `SdlcArtifacts`, `SdlcGates`, `SdlcJobTypes`), `SdlcPack`
  src/Tevrin.Infrastructure/  Persistence/TevrinDbContext + entity configs, Migrations/, LLM providers, Git providers, notification channels, MarketData/ (read-only Polymarket and Alpaca adapters)
                            Agents/Prompts/*.md — versioned prompt templates (SPEC FR-24)
  src/Tevrin.Engine.Domain/   pure engine: definition model, validator, hash, `PipelineStateMachine`, cascade, gate and artifact rules
  src/Tevrin.Engine.Runtime/  YAML loader, pipeline registry, job queue, LLM providers, artifact store, gates, notifications, run log, `AgentStageRunner`, MarketData/ (the market data interfaces the Infrastructure adapters implement)
  src/Tevrin.Engine.Api/      generic endpoints (definitions, pipeline runs, timeline, replay, gate inbox) and hub events
  src/Tevrin.ConsumerApi/     consumer API host (1.0.0): `/v1/*` for developer apps, access tokens validated locally (OpenIddict Validation), the §4.111 filter; contract `openapi/consumer-api.json`; `TEVRIN_HOST=consumer`, dev port 5082
  src/Tevrin.Hosting/         shared host setup: JSON console logging with the redacted request scope, OpenTelemetry, ProblemDetails with errorCode, forwarded headers, health endpoints, options validation, security headers; references no Tevrin project
  src/Tevrin.Platform.Domain/ pure platform rules (§4.103–§4.115): developer apps, initial access tokens, RFC 7591 registration profile, pack scopes; references `Tevrin.Engine.Domain` only (architecture test `PlatformDependencyTests`)
  src/Tevrin.Platform/        platform services shared by the API and auth hosts (`DeveloperAppStore`, `AddTevrinDeveloperApps()`); references `Tevrin.Platform.Domain`, `Tevrin.Engine.Runtime`, `Tevrin.Infrastructure`
  src/Tevrin.Packs/           the official packs (1.1.0, FR-579): each folder is the pack import format (FR-623: `tevrin-pack.yaml`, `agents/`, `artifacts/`, `rules/`, `pipelines/`), read by the same `PackImportReader` as user packs (`PackFolderReader`); `AddOfficialPacks()` registers every folder of Packs/ (`PackFolders` in `Tevrin.Engine.Domain`, by resource prefix `Packs/<pack id>/`) with the folder's guards, handlers and inputs sources (its `IPackServices`); the SDLC pack registration stays in `Tevrin.Api`; references `Tevrin.Engine.Runtime` only
    Packs/coach/              the coach pack (0.8.0): pipelines/, artifacts/, agents/, key constants (`CoachAgents`, `CoachArtifacts`, `CoachGates`), `CoachPack` (pack classes derive from `EmbeddedPack` in `Tevrin.Engine.Domain`), the `coach.velocity-load-rules` guard (`VelocityLoadRulesGuard`)
    Packs/careers/            the careers pack (0.9.0): pipelines/ (`job-application`, `job-digest`), artifacts/, agents/, rules/, key constants (`CareersAgents`, `CareersArtifacts`, `CareersGates`, `CareersGuardNames`, `CareersHandlerNames`), `CareersPack`, its pure guards and handlers (fit, traceability, render, track, digest stats) and its inputs sources
    Packs/studio/             the content studio pack (0.9.0): pipelines/ (`content-studio`), artifacts/, agents/, rules/, key constants, `StudioPack`, its pure guards (repeat topic, research grounding, script traceability, package rules) and the production pack render
    Packs/forecasting/        the forecasting desk (0.9.0): pipelines/ (`forecast`, `forecast-calibration`), artifacts/, agents/, rules/, `ForecastingPack`, its guards and handlers (snapshot, price, news grounding, resolve, calibration stats)
    Packs/markets/            the market research desk (0.9.0): pipelines/ (`market-research`), artifacts/, agents/, rules/, `MarketsPack`, its guards and handlers (snapshot, case grounding, risk limits, grade)
  tests/Tevrin.UnitTests/     domain + application tests
  tests/Tevrin.Packs.Tests/   the official packs' tests (1.1.0, FR-580), one folder per pack (Coach/, Careers/, Studio/, Forecasting/, Markets/: definitions, every §4 rule and worked example, the careers and studio render golden files in <Pack>/Golden/); `PackFolderTests` checks every pack folder, and Packs/sample/ is a test-only pack folder
  tests/Tevrin.Engine.Tests/ engine tests: definitions, state machine, agent stages, architecture rules; fixtures in Fixtures/ (`fixture-review.pipeline.yaml`)
  tests/Tevrin.IntegrationTests/ WebApplicationFactory + Testcontainers
    Characterisation/       SDLC end-to-end snapshots (Snapshots/*.json), frozen since 0.7.0 M54: CI runs scripts/ci/check-snapshots-frozen.sh
  openapi/api.json          GENERATED contract — commit, never hand-edit
  Directory.Build.props · Directory.Packages.props · global.json · dotnet-tools.json
frontend/
  src/api/generated/        GENERATED client — never hand-edit
  src/features/<feature>/   pages, components, hooks, tests (projects, artifacts, gates, execution, review, admin)
  src/app/                  Next.js App Router: (public) and (app) route groups, thin 'use client' pages that render feature pages
  src/engine/               engine UI (Pipeline tab, replay, gate inbox, prompt comparison): renders any definition; may not import src/features or src/app (ESLint boundary)
  src/server/               web-server helpers for server.ts (proxy, headers, CSP nonce, log redaction)
  server.ts                 custom Node server (dev and production)
  src/lib/                  errors (`errors.ts` over `errors/`), formatters (`format.ts`), permissions, config, query client
  src/mocks/                MSW handlers (typed with generated schemas), used by Vitest
  e2e/                      Playwright
deploy/
  k8s/base/                 namespace, db, api, web, migration job
  k8s/overlays/local/       docker-desktop overlay, secrets.env (git-ignored), secrets.env.example
  k8s/.generated/           GIT-IGNORED overlay written by deploy-local.sh (pins image tags)
  scripts/                  deploy-local.sh, teardown-local.sh, smoke.sh, validate-manifests.sh (offline render, no real secrets needed),
                            smoke-remote.sh (+ smoke-ws.mjs) for a deployed Railway URL
  railway/                  Railway ops docs (README.md) and variable inventory (variables.md)
.railway/                   Railway IaC (railway.ts), applied with `railway config plan|apply`
scripts/ci/check-generated.sh  CI: fails if generated files differ from what is committed
scripts/ci/check-snapshots-frozen.sh  CI: fails if a characterisation snapshot or golden prompt differs from the commit it names (FR-640)
scripts/ci/check-version.sh    CI + release deploy: the three version sources agree (and equal the release tag)
docker-compose.yml          dev-loop database only
.github/workflows/ci.yml · deploy.yml   CI gate · Railway deploy (preview after CI on main, production on a published release or dispatch); both environments run the reusable deploy-environment.yml
.github/workflows/docs.yml         docs site build + link check, deployed to GitHub Pages (FR-226)
SPEC.md · PROGRESS.md                          the version being built (none between versions)
STACK.md · CLAUDE.md                           stack packs and conventions
docs/                       Jekyll + just-the-docs site (index.md, _config.yml, Gemfile) and the version archive:
  index.md                  site home
  getting-started/ guides/ operations/ reference/ history/   site sections (front matter: title, nav_order, parent)
  brand.md                  logo files, colours, usage rules
  0.1.0 … 1.0.0/            frozen SPEC.md + PROGRESS.md + research (never edit except links; no front matter)
  0.6.0/brand/               brand assets (used by the frontend generator and the docs site logo)
```

## Commands

```bash
# Dev loop (one-off setup: cp .env.example .env, pick a password, then the command below; the dev-loop database and user stay `aide`)
#   cd backend && dotnet tool restore && dotnet user-secrets set ConnectionStrings:Tevrin "Host=localhost;Port=5432;Database=aide;Username=aide;Password=<from .env>" --project src/Tevrin.Api
#   then the same ConnectionStrings:Tevrin for --project src/Tevrin.Auth, and one web client secret on both (FR-540):
#   s=$(openssl rand -hex 32); for p in Api Auth; do dotnet user-secrets set Auth:WebClient:ClientSecret "$s" --project src/Tevrin.$p; done
docker compose up -d db                                   # dev database (PostgreSQL 18, values from .env)
dotnet run --project backend/src/Tevrin.Auth                # http://localhost:5081 (sign-in pages; the web app signs in only through it)
dotnet run --project backend/src/Tevrin.Api                 # http://localhost:5080
npm --prefix frontend run dev                             # http://localhost:3000 (proxies /api + WebSockets → BACKEND_URL, default 5080)

# Backend
cd backend && dotnet build -warnaserror && dotnet test && dotnet format --verify-no-changes
dotnet ef migrations add <Name> --project src/Tevrin.Infrastructure --startup-project src/Tevrin.Api
dotnet ef database update --project src/Tevrin.Infrastructure --startup-project src/Tevrin.Api   # apply to the dev DB
dotnet build src/Tevrin.Api                                 # regenerates openapi/api.json

# Frontend
cd frontend && npm run typecheck && npm run lint && npm test && npm run build
npm run gen:api                                           # regenerate client from ../backend/openapi/api.json
npm run test:e2e                                          # Playwright (BASE_URL=http://localhost:3000 default, or http://localhost:8080) — CI runs it; not locally on this machine

# Local Kubernetes (Docker Desktop)
./deploy/scripts/deploy-local.sh                          # build images, apply, migrate, roll out, smoke test → http://localhost:8080
./deploy/scripts/teardown-local.sh                        # remove app (keeps DB data unless --wipe-data)

# Railway (deploys go through .github/workflows/deploy.yml, not from this machine)
railway config plan                                       # read-only diff of Railway vs .railway/railway.ts
bash deploy/scripts/smoke-remote.sh <web-url>             # smoke test a deployed environment
```

Agents follow STACK.md autonomy `preview`: they may deploy `preview`, and touch production only when Ben asks explicitly in the session. Publishing a release deploys production, so it follows the same rule (see Releases).

**Gate** (what GitHub Actions CI runs, in `.github/workflows/ci.yml`. **Don't run it locally:** see Commit gate below):
```bash
(cd backend && dotnet build -warnaserror && dotnet test && dotnet format --verify-no-changes) && (cd frontend && npm run typecheck && npm run lint && npm test && npm run build) && ./deploy/scripts/validate-manifests.sh
```

## Commit gate: review locally, gate on CI

This machine doesn't have the memory to run Docker Desktop, Testcontainers integration tests and E2E alongside the
build, so **the gate runs on GitHub Actions, not locally.** This overrides any skill or agent instruction to run the gate,
the tests or a local deploy before committing. That includes `orchestrate-stack` §7 steps 1 and 5, the "Done when: <gate
commands>" lines in its briefs, `stack-reviewer` "runs the gates", and `build-from-spec`.

For every phase or fix:

1. **Review first.** Launch the step reviewer (`stack-reviewer`) on the diff, with the requirement IDs, spec sections,
   base SHA and packs. It reviews statically (reading code, tests, contract and config) and **doesn't run** the gate,
   tests, Docker or deploys. Fix its Critical and Major findings through the owning agent before committing. The point
   of this step is to catch what CI would catch.
2. **Local commands are limited to:**
   - producing files that must be committed: `dotnet build src/Tevrin.Api` (contract), `npm run gen:api`,
     `dotnet ef migrations add`, and Next.js/route generation if a tool writes committed files
   - optionally, single quick checks on the touched layer, one at a time: `npm run typecheck`, `npm run lint`, a single
     Vitest file, `dotnet build` of one project

   **Never run locally:** the full `dotnet test` (integration tests start PostgreSQL in Docker), Playwright E2E,
   `docker build`, `docker compose`, `deploy-local.sh`, or the whole gate command.
3. **Commit and push** to the current build or release branch (e.g. `build/tevrin-0.6.1`, `release/0.6.1`). This is
   standing permission to push **build and release branches only.** Never push to `main`, never force-push, and never amend a pushed commit. Use the commit format
   `phase N: <summary> (<IDs>)` or `fix: <summary> (<IDs>)`.
4. **Wait for CI on that commit.**
   - Find the run: `gh run list --branch <branch> --commit <sha> --json databaseId,status,conclusion,name`.
   - Wait for it in the background: `gh run watch <id> --exit-status`.
   - On failure, read the logs: `gh run view <id> --log-failed`. For job detail use
     `gh run view <id> --json jobs`, and download artifacts (test results) with `gh run download <id>`.
5. **Fix and repeat.** Send each failure to the owning agent. Review the fix diff (step 1), commit a new commit, push,
   and wait for CI again, until the head commit's run is green. A phase is done only when **CI is green on its head
   commit.** CI skips commits that only touch `*.md`, `docs/**` or `.claude/**`, so for those, the latest code commit's
   run counts. Record the run URL in PROGRESS.md.
6. **Local Kubernetes and three-browser E2E** aren't part of the agent gate. CI's image builds, manifest render and
   Chromium E2E stand in for them. List anything that still needs a manual Docker Desktop check under "Manual checks"
   in PROGRESS.md for Ben to run.

If CI can't run (no `gh` auth, Actions outage), stop and tell Ben. Don't fall back to running the gate locally.

The `ci-gate-loop` skill walks through these steps, with a map of what each CI job and `scripts/ci` check enforces. If
a characterisation snapshot or golden prompt differs, load `characterisation-snapshot`. For SPEC changes, load
`spec-amend`.

## Releases

Starting a version, the build and release PRs, and tagging are in the `tevrin-release` skill, with its hard stops.

A release is a semver tag `x.y.z` (no `v` prefix) on a `main` merge commit plus a GitHub release from it (SPEC FR-230,
FR-231, D-V6-25). **Publishing the release deploys `production`** (`deploy.yml`, after the `production` environment's
reviewer approves). Ben tags and releases, or an agent does, **only after Ben confirms the version and commit in the
session.** Tag pushes and releases are outside the build-branch push permission in the Commit gate.

**Version workflow (from 0.6.1).** Each version ships in two PRs:

1. **Build PR.** Build on `build/tevrin-<x.y.z>` with the root SPEC/PROGRESS. When every milestone is green on CI, open a
   PR to `main` with the code only: version bumped, changelog entry with `date: null`, no history page, SPEC/PROGRESS
   still at the root. Ben merges it, and `preview` deploys after CI on `main`.
2. **Preview test.** Ben tests the version on `preview`. Fixes go on a new build branch and PR, through the same commit
   gate. Agents don't start the release prep until Ben confirms in the session that the version is ready.
3. **Release PR.** On Ben's confirmation, an agent branches `release/<x.y.z>` from `main` and adds the release prep and
   docs: the changelog `date`, SPEC/PROGRESS moved to `docs/<x.y.z>/` (with the frozen-folder defaults in
   `docs/_config.yml`), a row in the Versions table, `docs/history/<x.y.z>.md` and the docs-site guide updates. Push,
   wait for green CI, then open the PR. Ben merges it.
4. **Tag and release** with the steps below, after Ben confirms the version and commit.

0. **Once:** the `production` GitHub environment is set up as in `docs/operations/releases.md` (required reviewer,
   secrets, deployment branches and tags `main` + `*.*.*`). If it isn't, stop and tell Ben: don't publish.
1. **Ready:** the version's PR is merged into `main`, the root SPEC/PROGRESS are in `docs/<x.y.z>/` with a row above, and
   the changelog entry has its release date (`date`, not `null`).
2. **Confirm with Ben:** the version `x.y.z` and the commit: the newest `main` commit with a green CI run
   (`gh run list --workflow ci.yml --branch main --status success --limit 1 --json headSha`). CI skips docs-only
   commits, so that may not be `origin/main`'s head.
3. **Check:** `git checkout --detach <sha> && bash scripts/ci/check-version.sh x.y.z` passes (it also requires the
   changelog date).
4. **Tag:** `git tag -a x.y.z <sha> -m "Tevrin x.y.z"` then `git push origin x.y.z`. Never move, delete or re-push a
   tag a release uses; ship a fix as the next patch version.
5. **Release:** `gh release create x.y.z --verify-tag --latest --title "Tevrin x.y.z" --notes-file <notes>`, the notes
   built from `docs/history/<x.y.z>.md` and the changelog entry, plus `--generate-notes` for the PR list if wanted.
6. **Watch the deploy:** `gh run list --workflow deploy.yml --event release --limit 1`, then `gh run watch <id>
   --exit-status`. It waits for Ben's approval on the `production` environment. Report the result and the smoke test.
   If it fails, follow the job summary's rollback steps; don't re-tag.

Pre-releases, and releases that aren't the repo's latest (e.g. backfilled 0.1.0–0.5.0, created with `--latest=false`),
never deploy. Promoting a pre-release to a full release doesn't deploy either (GitHub sends `released`, not
`published`): publish a new patch version instead.

## Rules that must not be broken

1. `openapi/api.json` and `frontend/src/api/generated/` are generated. Regenerate them, and never hand-edit them. API changes are additive unless SPEC.md records a breaking-change decision.
2. The frontend calls the backend only through the generated client, at same-origin `/api`. No hard-coded hosts.
3. Business rules live in `Tevrin.Domain` (SDLC) and `Tevrin.Engine.Domain` (engine), pure and unit-tested. Endpoints stay thin.
4. Errors are ProblemDetails with an `errorCode` from the spec's error table. The frontend maps those codes to copy in one place.
5. Every schema change is an EF Core migration. Never edit a committed migration (one exception: the 1.1.0 baseline replaced every migration up to 1.0.0 and reuses the last 1.0.0 id, SPEC §4.128, D-1.1.0-7; CI's `migration-baseline` job, `scripts/ci/check-migration-baseline.sh`, proves it equals the 1.0.0 migrations), and never use `EnsureCreated` outside tests.
6. Secrets are never committed: user-secrets for the dev loop, `deploy/k8s/overlays/local/secrets.env` (git-ignored) for Kubernetes. This includes LLM provider keys and GitHub credentials.
7. Deploy scripts target only the `docker-desktop` Kubernetes context.
8. Project lifecycle changes go only through the engine state machine running the SDLC definition (`sdlc.pipeline.yaml`). Every allowed and forbidden SDLC phase/status transition has a unit test (`SdlcLifecycleTransitionTests`).
9. Artifacts are immutable once `locked`. New content means a new version with a content hash and parent version; invalidation and rollback never rewrite history.
10. Agent (LLM) calls sit behind one provider abstraction, are never made from endpoints directly, and are faked in tests — no test hits a real provider API.

## Conventions

- C#: nullable on, warnings as errors, async with a `CancellationToken`, `TypedResults`, `ILogger` message templates, `TimeProvider` injected.
- TS: strict, no `any`. Server state lives in TanStack Query, and environment values come from same-origin config, not `NEXT_PUBLIC_*`, unless they're build-time constants. `BACKEND_URL` is server-only.
- Names: C# PascalCase, TS files kebab-case, components PascalCase, DB tables and columns snake_case (`UseSnakeCaseNamingConvention()`, matching the old schema).
- Data: `Guid.CreateVersion7()` keys, UTC `timestamptz` only (from `TimeProvider`), enums stored as strings, `xmin` concurrency token on aggregates edited concurrently (→ 409 `CONFLICT`), `jsonb` only for genuinely schemaless payloads (event payloads, agent outputs).

## Workflow

Use the `orchestrate-stack` skill for multi-phase work (0.3.0 onwards). It loads the packs named in [`STACK.md`](STACK.md). 0.1.0 and 0.2.0 were built with `build-from-spec`. Either way, the commit gate above replaces the skill's local gate and local-run steps.

## Definition of done

- The step reviewer has no open Critical or Major findings, and GitHub Actions CI is green on the pushed head commit (see
  Commit gate). New behaviour has tests named after the requirement IDs.
- Contract and client are regenerated (if the API changed).
- Migration added and reviewed (if the schema changed).
- Docker Desktop redeploy and smoke test: not run by agents on this machine. They're listed under "Manual checks" in
  PROGRESS.md for Ben.
- SPEC.md is updated if behaviour differs from it.
