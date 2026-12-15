# Tevrin — Specification (1.0.0)

2026-12-03, updated 2026-12-13 · Ben Fielder · **1.0.0**, built on 0.9.0. Earlier versions: [`docs/0.1.0/SPEC.md`](../0.1.0/SPEC.md) … [`docs/0.9.0/SPEC.md`](../0.9.0/SPEC.md). Stack: [`STACK.md`](../../STACK.md). Sources:
- Ben's brief (2026-12-03): separate engine projects from SDLC projects; let users build their own engine packs (agents, artefact templates, tools, communication flows, a drag-and-drop pipeline canvas); visualise runs; publish packs to a public or private marketplace; developer apps with OAuth credentials and a per-pack scope; a separate auth server (OpenIddict) and a separate public consumer API; integration docs; an architecture diagram; a refactoring pass; a plan to ship in several PRs.
- The two interview rounds of 2026-12-03 (D-1.0.0-1 to D-1.0.0-8).
- Research on OpenIddict as of 2026-12-03 (§8.1) and a survey of the codebase (§9.4).
- **Ben's follow-up (2026-12-03):** make the five compiled packs data where possible, with rules users can add as those packs use. A catalogue of all 31 compiled guards and handlers (§4.121), research on .NET expression libraries (§8.2), and a third interview (D-1.0.0-30 to D-1.0.0-34) led to §3.8.
- **Ben's answers to the open questions (2026-12-03):** recorded as D-1.0.0-43 to D-1.0.0-52. They fix the public domains, add consumer-supplied secrets (§3.9), and settle what waits for 1.1.0.
- **Ben's additions (2026-12-10), after PR 6 merged:**
  - a bug fix: Markdown run inputs were refused as invalid JSON
  - Tevrin web signing in through the IdP as an OIDC client
  - SDLC projects renamed to Build projects
  - a marketing site that leads with Tevrin Engine and covers every part of Tevrin, with no repository links or self-hosting copy
  - the docs brought up to date, with the official pack guides in their own folder

  The answers to the questions on them are recorded as D-1.0.0-70 to D-1.0.0-83, and the work is planned as PR 7 to PR 9.
- **Ben's additions (2026-12-13), after PR 8 opened:** a brand refresh and a UI overhaul of the marketing site, the `auth` pages and the app, from Ben's research note [`docs/1.0.0/Tevrin design research AI product sites, app UI and logo.md`](Tevrin%20design%20research%20AI%20product%20sites,%20app%20UI%20and%20logo.md), its logo options ([`docs/1.0.0/logo-options.png`](logo-options.png)) and three skills in `.claude/skills/` (`ai-brand-direction`, `ai-product-marketing-site`, `agent-app-ui`). A complete design overhaul is allowed as long as every feature stays. Two interview rounds are recorded as D-1.0.0-88 to D-1.0.0-97. The work is PR 9 (brand, marketing site and docs) and a new PR 10 (app UI), so the release moves to M117 (§3.14, §3.15).

> **How this spec relates to 0.1.0–0.9.0.** 1.0.0 is an increment on 0.9.0. **Everything in the earlier specs stays in force unless this document amends it** (§3.0). New requirements continue from **FR-430**, domain rules from **§4.101**, decisions use **`D-1.0.0-n`**, and milestones continue from **M83**. Earlier tests stay green unless an amendment changes what they assert. When one does, update the test and name the amendment in it.

**Words used here**

| Word | Meaning |
| --- | --- |
| **SDLC project**, **Build project** | A project as it is today: a repository and the Refinement → Release lifecycle. `kind = sdlc`. From PR 7 the UI calls it a **Build project** (`/build`). The marketing site calls this part of the product **Tevrin Build**, and engine projects with packs, the marketplace and apps **Tevrin Engine** |
| **Engine project** | A workspace with no repository that holds one pack and its runs. `kind = engine` |
| **Pack** | A bundle the engine runs: agents, artefact templates, tools, communication flows and one or more pipelines. A **user pack** is data built in an engine project. An **official pack** is compiled into Tevrin (coach, careers, studio, forecasting, markets) |
| **Pack version** | An immutable snapshot of a pack. Runs pin one |
| **Workflow** | What a consumer calls a published pack. The consumer API says `workflows` |
| **Developer app** | An OAuth client a user registers so their own software can run workflows |
| **App workspace** | A hidden project (`kind = app`) that holds one app's runs of one pack for one subject (§4.112) |
| **Rule** | A pack component with no code: a **check** (returns findings), a **computation** (builds a JSON artefact from formulas) or a **data source** (a declared HTTPS `GET`) (§3.8) |
| **Formula** | A short expression in Tevrin's own bounded language (§4.117) |
| **Hosts** | `api` (private, behind the web server), `auth` (public) and `consumer-api` (public) |

## 1. Overview

Until 0.9.0, Tevrin had one kind of project, and every pack was C# compiled into the product. A coaching run lived in the Pipeline tab of an SDLC project that needed a repository it never used. 1.0.0 turns the engine into a product of its own:

1. **Two kinds of project.** SDLC projects keep the governed software lifecycle and lose the Pipeline tab. **Engine projects** are new: they have their own list, and the old Pipeline page is the base of their pages.
2. **A pack builder.** In an engine project a user creates or uploads agents, artefact templates, HTTP tools and communication flows, and wires them into a pipeline on a drag-and-drop canvas. The result is a pack stored as data. No user code runs on Tevrin.
3. **Runs you can see.** Each run is drawn as the pipeline graph with live stage status. Users switch between runs, read the artefacts and decide gates inside the project.
4. **A marketplace.** An owner publishes a pack version as public, or as private with an email invite list. The five official packs are listed too.
5. **Developer apps.** A user registers an app and gets OAuth client credentials. The app requests access to a workflow and is granted that workflow's scope. It then starts and reads runs through a public **consumer API**. The app owner sees those runs in Tevrin.
6. **Two new servers.** An OAuth 2.0 authorization server (`auth`, built on OpenIddict) with dynamic client registration, and the consumer API (`consumer-api`). Both are public. The existing API stays private.
7. **Rules without code.** Users add checks, computations and data sources to a pack from a catalogue, with formulas for scores and thresholds. The five official packs are rebuilt on the same parts wherever their behaviour stays identical, so most of their C# goes (§3.8).
8. **A smaller codebase per part.** Shared hosting code, one pack loader, one error-code table and a file-size ratchet (§3.1).
9. **One sign-in.** From PR 8 the web app signs in through `auth` as an OpenID Connect client, so passwords and Git-host sign-in go through Tevrin's own identity provider (§3.11).
10. **Tevrin Engine first.** SDLC projects become Build projects, and the marketing site and docs present Tevrin Engine and Tevrin Build, leading with the engine (§3.10, §3.12, §3.13).
11. **A brand of its own, and a control surface for agents.** The mark becomes one colour with one indigo signal segment, and its segments become Tevrin's live run indicator. The marketing site shows a real pack run with a gate, honest proof, a sample run without an account and a pricing page. The app surfaces what agents are doing and when a person is needed: one status vocabulary, "Waiting for you" first, gate cards that state consequences, a Why panel, role cards and a filterable timeline (§3.14, §3.15).

Success means:
- A user with no repository creates an engine project, builds a two-agent pipeline with a gate on the canvas, runs it on the Fake provider and approves the gate, without leaving the engine project.
- The same pack is published, an app is registered, access is requested, and a script using only the documented requests gets a token, starts a run, approves the gate and reads the artefact.
- A token without a pack's scope **never** starts or reads a run of that pack: the token endpoint refuses the scope, and the consumer API refuses the call.
- A private pack is invisible (404) to every account not on its invite list.
- An HTTP tool **never** reaches a private address, and a destructive one never runs without an approval.
- After PR 1, `backend/openapi/api.json`, every definition hash and every SDLC characterisation snapshot are unchanged.
- A user builds a check that rejects a draft citing a fact id that doesn't exist, with no code, and sees the finding fed back to the agent.
- Each official guard or handler listed as **Convert** in §4.121 is data, and every existing test of it passes with its assertions unchanged.
- Every §4 worked example is a unit test.
- A user starts a run with a Markdown input typed or uploaded in the Start run dialog.
- A new user creates an account and signs in on `auth`, and returns to the page they asked for. No password is ever sent to the web domain.
- A visitor to `/` learns about Tevrin Engine first and can find every part of Tevrin, with no repository link and no self-hosting copy.
- A visitor plays the sample run on `/demo` and approves its gate without an account.
- From any run page, a user can tell within five seconds whether they are needed: "Waiting for you" shows in the run header, the tab's icon and on Home.
- After PR 10, every route and every action that existed before it still works (FR-574).

**In scope:** the refactoring (§3.1); engine projects and the move of existing non-SDLC runs (§3.2); the pack builder and HTTP tools (§3.3); consumer-supplied secrets (§3.9); rules, formulas, data sources and the conversion of the official packs (§3.8); the auth server and developer apps (§3.4); the marketplace and access grants (§3.5); the consumer API, app runs and app webhooks (§3.6); docs and release (§3.7); Markdown run inputs and Build projects (§3.10); web sign-in through the IdP (§3.11); the marketing site (§3.12); the docs refresh (§3.13); the brand system (§3.14); the app UI overhaul (§3.15).

**Out of scope:**
- **User code on Tevrin:** no uploaded guards, handlers, scripts or containers. Formulas are bounded expressions with no loops, no user functions and no I/O (§4.117), not code (D-1.0.0-1, D-1.0.0-34).
- **A template language for rendering documents.** The two Markdown renders stay compiled. To be looked at for the next version (D-1.0.0-49).
- **Writing requests in data sources.** A data source is a `GET`. Agents' HTTP tools may still write (§4.107).
- **Converting the coach load rules**, and any official check that fails the parity rule (§4.121). They stay compiled.
- **MCP servers** as tools (D-1.0.0-1).
- **"Sign in with Tevrin" for other clients:** only Tevrin web uses the authorization code flow (§3.11). Developer apps, consent screens and refresh tokens wait for 1.1.0 (D-1.0.0-73; the 2026-12-10 amendment of D-1.0.0-2).
- **Self-hosting on the marketing site:** no install pages or repository links there for now (D-1.0.0-79). The operator docs stay.
- **Billing, prices and payouts.** App runs use the app owner's LLM keys (D-1.0.0-3). The `/pricing` page says Tevrin is free while in preview (FR-562).
- **Agent controls that need engine changes:** a default approval mode per pack shown as a dial you can turn, run budgets with a "Continue past budget?" gate, pause and resume on a live engine run, and a "Take over" action on gates. PR 10 shows what the engine already records and changes no API (D-1.0.0-89). Likely 1.1.0.
- **A live demo without an account.** `/demo` replays sample data in the browser; it calls no API (D-1.0.0-92).
- **A display typeface.** Headlines keep Geist with their own treatment (D-1.0.0-91).
- **Installing another user's marketplace pack into an engine project.** Marketplace packs are consumed by apps. Engine projects run their own pack or an official one. Not in 1.0.0; perhaps later (D-1.0.0-44).
- **Shared ownership of an app** (teams). An app belongs to one user (D-1.0.0-8).
- **Reviews, ratings, featured listings and moderation queues.** An admin can withdraw a listing (FR-481).
- **Squashing migrations**, and slimming the SDLC onto the engine (D-1.0.0-7). Both are noted in §9.4 as later work.
- **RFC 7592 client management, `private_key_jwt` and "Sign in with Tevrin"**: likely 1.1.0 (D-1.0.0-45). mTLS and DPoP are not planned.
- **A fourth worker host.** Jobs still run inside `api` (D-1.0.0-16).

## 2. Users and permissions

System roles (User, Admin) and project roles (Viewer, Contributor, Owner) are unchanged. Engine projects reuse project membership. A developer app has exactly one owner. An admin who isn't a member counts as Owner, as today.

| Action | Who | Unauthorised |
| --- | --- | --- |
| Create an engine project; register a developer app | Any signed-in user | 401 `UNAUTHENTICATED` |
| Read an engine project, its pack, runs and artefacts | Viewer and up | 404 `NOT_FOUND` |
| Edit agents, artefact templates, tools, rules, flows and pipelines; import files; test a tool or a rule; start a draft run; submit an input; retry a stage | Contributor and up | 403 `FORBIDDEN` |
| Set or replace a pack secret (used by tools and data sources) | Owner | 403 `FORBIDDEN` |
| Set who provides each pack secret (publisher, either, consumer) | Owner of the pack's engine project | 403 `FORBIDDEN` |
| Decide gates; cancel or roll back a run; manage schedules and webhooks; lock a project artefact | Owner (as 0.8.0) | 403 `FORBIDDEN` |
| Publish a version; edit the listing and invite list; unlist; withdraw; block or unblock an app | Owner of the pack's engine project | 403 `FORBIDDEN` |
| Browse the marketplace; open a public listing | Any signed-in user | 401 |
| Open a private listing | Accounts whose **verified** email is invited, the pack's project members, admins | 404 `NOT_FOUND` |
| Read, edit, disable or delete an app; rotate its secret; request or remove access; set its LLM binding and webhooks; read its runs; decide its gates | The app's owner | 404 `NOT_FOUND` |
| Give, replace or remove an app's own value for a workflow's secret | The app's owner, in a browser session | 404 `NOT_FOUND`; 403 `FORBIDDEN` with a PAT |
| See which apps have access to a pack, with run counts only | Owner of the pack's engine project | 403 `FORBIDDEN` |
| Read every app; disable an app; withdraw any listing; unlist an official pack | Admin | 403 `FORBIDDEN` |
| Call the consumer API | A developer app's access token (§4.111) | 401 / 403 / 404 as §4.111 |
| Register a client at `POST /connect/register` | Holder of a valid initial access token (FR-474) | 401 `invalid_token` |

A pack's publisher **never** reads a consumer app's runs, inputs or artefacts. A publisher **never** reads a consumer's secret values, and a consumer never reads the publisher's. A consumer **never** reads a pack's prompts, its tools' URLs, headers or secrets, or any schema other than those of its inputs and outputs.

Auth: the web app keeps the `tevrin.auth` cookie and `tevrin_pat_…` tokens. From PR 8 that cookie is set only after an OIDC sign-in on `auth` (§3.11). Anyone may open the `auth` sign-in and registration pages; registration is open, as today. Developer apps use OAuth 2.0 client credentials against `auth`. Personal access tokens do **not** authenticate to the consumer API, and OAuth access tokens do **not** authenticate to `api`.

## 3. Functional requirements

### 3.0 Amended earlier requirements

| Earlier | What changes | Where |
| --- | --- | --- |
| 0.7.0 FR-306 (a Pipeline tab on every project) | SDLC projects have no Pipeline tab or `/pipeline` routes. The page moves to engine projects | FR-446, FR-447 |
| 0.8.0 FR-334 (an engine run starts on any project) | A pipeline runs only on a project of the matching kind | FR-443, §4.101 |
| 0.9.0 FR-372 (Project artifacts on the Pipeline tab) | The section lives on the engine project's Runs page | FR-446 |
| 0.9.0 §1 "runtime definition upload stays out" | Definitions, prompts, schemas and tools can come from the database | FR-463, FR-464 |
| 0.7.0 definition pinning (prompts and schemas read from the current build by name) | Runs of a user pack also pin a pack version, and read prompts, schemas and tools from it. Official packs are unchanged | FR-464 |
| 0.8.0 tools (always compiled `IAgentTool`) | A user pack's tools are declared HTTP requests run by one engine tool executor | FR-455, FR-456 |
| 0.7.0–0.9.0 guards and handlers (compiled, named by packs; the engine passes a guard only the stage output) | A stage may name a **rule** instead. The engine supplies declared inputs to rules, guards and handlers alike | FR-509, FR-512, FR-515, FR-516 |
| 0.9.0 FR-408, FR-419 (market data only through compiled host adapters) | The desks read market data through declared data sources where parity holds. "Packs make no network calls" still holds for pack assemblies: the engine makes the call | FR-516, FR-518 |
| 0.9.0 pack definitions (`version: 1`) | A converted pipeline gets a new definition version. Runs pinned to a 0.9.0 definition keep working through aliases | FR-519 |
| STACK "the API has no public domain", "routes live under `/api`" | Still true for `api`. `auth` serves `/connect/*` and `/.well-known/*`; `consumer-api` serves `/v1/*`. Both are public | FR-468, FR-490 |
| `/gates` inbox links only SDLC artefacts | Every gate links to its run in the right project or app | FR-448 |
| FR-3 registration (email not verified) | Adds optional email verification, needed only for private invites | FR-483 |
| CLAUDE.md rule 5, layout and commands; STACK.md conventions | Updated for three hosts and the new projects | FR-430 |
| 0.1.0 FR-1 (register and sign in with a cookie session); 0.1.0 FR-2 and 0.2.0 FR-80 (Git-host sign-in) | Registration and sign-in happen on `auth`. `api` keeps a cookie session after an OIDC sign-in. Git-host sign-in runs in `api` and hands over to `auth` | FR-530–FR-538 |
| 1.0.0 FR-468 (client credentials only) and FR-477 (no cookies, no Data Protection on `auth`) | `auth` adds the code flow for `tevrin-web`, a session cookie and its own key ring | FR-530, FR-532, FR-534 |
| 1.0.0 FR-445 (nav "Projects", order) and the 0.3.0 `/projects` routes | "Build projects" at `/build`, with redirects; Engine projects first | FR-527–FR-529 |
| 0.6.0 FR-210–FR-218 (marketing shell, home, product, how it works, integrations, self-host, security, FAQ) | Engine-first content, new product pages, no Self-host page or repository links | FR-541–FR-547 |
| 1.0.0 FR-505 (the five pack guides in `docs/guides/`) | They move to `docs/packs/` | FR-548 |
| 0.6.0 FR-196 (brand assets in `docs/0.6.0/brand/`, gradient mark) | A one-colour mark with one indigo signal segment, a small-size mark, and run-state icons. New sources in `docs/1.0.0/brand/`; `docs/0.6.0/brand/` stays frozen | FR-551–FR-553, FR-558 |
| 0.6.0 FR-202, FR-203, FR-205 (tokens, typography, components) and §4.31 (badge tones) | Warm neutral surfaces, cyan and the brand gradient retired, indigo as the one signal colour, a headline and label treatment for Geist, one status vocabulary | FR-554, FR-555, FR-565 |
| 0.6.0 FR-206, FR-207 (shell, Home) | A denser, lower-chrome shell; Home opens with "Waiting for you" | FR-564, FR-566 |
| 1.0.0 FR-542, FR-545, FR-546 as written on 2026-12-10 (12 home sections; Get started and Read the docs in the hero; header links) | Nine sections, a **Run a sample** button, `/pricing` and `/demo` | FR-542, FR-545, FR-546, FR-559–FR-563 |
| 1.0.0 §7.2 (the `auth` pages' look) | The same brand, type and colour roles as the marketing site | FR-557 |

### 3.1 Foundations and refactoring (PR 1: M83–M85)

Behaviour does not change in this PR. Evidence for each item is in §9.4.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-430 | **Start 1.0.0.** The three version sources say `1.0.0`, and the changelog entry has `date: null` and a **Breaking** highlight (the Pipeline tab moves). `SPEC.md` and `PROGRESS.md` are at the root. CLAUDE.md and STACK.md describe the build, and are updated again as each PR adds a host or project | docs + backend + frontend |
| FR-431 | **Shared hosting library.** A new `Tevrin.Hosting` project holds what every host needs: JSON console logging with the redacted request scope, OpenTelemetry setup, ProblemDetails with `errorCode`, forwarded headers, health endpoints (`/…/health/live`, `/…/health/ready`), options validation and security headers. `Tevrin.Api` uses it and loses its own copies | backend |
| FR-432 | **Slim persistence registration.** `AddTevrinPersistence()` (in `Tevrin.Infrastructure/Persistence`) registers the `TevrinDbContext`, its interceptors and the secret protector, and nothing else. `AddTevrinInfrastructure()` calls it and adds the rest (Git, LLM, deployments, trackers, catalogs). The host binds the market data adapters (`AddPolymarketMarketData()`, `AddAlpacaMarketData()`) next to `AddOfficialPacks()`. The context, its migrations and the one migration bundle stay where they are | backend + data |
| FR-433 | **One official pack loader.** An `EmbeddedPack` base in `Tevrin.Engine.Domain` reads a pack's embedded `Definitions/`, `Schemas/` and `Prompts/` by convention and registers them. The five packs derive from it and lose their copies of `Open`, `ReadText` and the registration loops. A new `Tevrin.Packs.Hosting` project references the five packs and exposes `AddOfficialPacks()`, which registers each pack with its guards, handlers and inputs sources (moved from `Tevrin.Api/Pipelines/*Registration.cs`, sharing one `PackInputsSource` base). `Tevrin.Api` calls it. The SDLC pack's registration stays in `Tevrin.Api` | backend |
| FR-434 | **One error-code table.** `Tevrin.Domain.Common.ErrorCodes` re-exports the engine's constants instead of declaring the 34 strings again. A test fails if a code string is declared in two places | backend |
| FR-435 | **Remove dead code**: the empty test folders left over from the rename (already gone from git; FR-435 confirms they stay gone); the second `prettyJson`; the TanStack porting recipe and unused compatibility hooks in `lib/navigation.ts` (only those with no caller). The one-off start-up backfill services are removed: `LlmCredentialLast4Backfill` (added in 0.2.0 for 0.1.0 data) and `PipelineRunBackfillService` (added in 0.7.0 for 0.6.1 data). The lazy run creation for a project with no runs stays, because the SDLC dual write uses it: Ben confirmed both Railway environments have run them (D-1.0.0-48). The upgrade page says an instance must have run 0.9.0 once before upgrading to 1.0.0 | backend + frontend |
| FR-436 | **File-size ratchet.** `scripts/ci/check-file-size.sh` (§4.116) runs in CI. PR 1 splits, by responsibility and with no behaviour change: `StackCatalogLoader.cs` (1,781 lines), `WorkingCopies.cs` (1,307), `StackProfile.cs` (1,211), `GitProviders.cs` (1,081), `DevSeeder.cs` (1,085), `new-project-wizard.tsx` (2,100), `lib/errors.ts` (1,532, split by area behind the same single export), `mocks/handlers/deployments.ts` (1,765) and `mocks/handlers/projects.ts` (1,417) | backend + frontend + CI |
| FR-437 | **Shared frontend formatters.** `formatDateTime`, `formatNumber`, `formatCost` and `formatDuration` live once in `src/lib/format.ts`. `src/engine` and `src/features` import them from there (the engine boundary allows `src/lib`) | frontend |
| FR-438 | **One deploy job.** `.github/workflows/deploy.yml` calls a reusable workflow `deploy-environment.yml` for `preview` and `production` instead of two near-identical 230-line jobs. Triggers, approvals, the drift check, the order of `railway up` and the smoke test are unchanged | CI |
| FR-439 | **Proof of no behaviour change.** After PR 1: `backend/openapi/api.json` is unchanged from 0.9.0 (its `info.version` is the fixed string `v1`); every pinned definition hash test passes unedited; the characterisation snapshots are unchanged; no migration is added | backend + CI |

**FR-430–FR-439 acceptance**
- Given PR 1's head, when CI runs `check-generated.sh`, `check-snapshots-frozen.sh` and the hash tests, then all pass with no snapshot or hash edited (FR-439).
- Given `Tevrin.Pack.Coach`, then it has no `GetManifestResourceStream` call, and `impulse-coach`'s definition hash equals the 0.9.0 value (FR-433).
- Given a new 700-line `.cs` file, then `check-file-size.sh` fails and names it. Given `StackProfile.cs` grows past its allowlisted size, then it fails (FR-436, §4.116).
- Given `EngineErrorCodes.RunAlreadyActive`, then `ErrorCodes.RunAlreadyActive` is the same constant, and a grep-based test finds `"RUN_ALREADY_ACTIVE"` declared once (FR-434).
- Given PR 1's head, then `check-version.sh` passes with `1.0.0` in all three sources and the changelog's newest entry has `date: null` (FR-430).
- Given a push to `main` and a published release, then `deploy.yml` runs the same steps for each environment as before (FR-438).
- Given `Tevrin.Api/Program.cs`, then logging, telemetry, ProblemDetails, forwarded headers and health checks are registered by `Tevrin.Hosting` calls, and a test host that calls only `AddTevrinPersistence()` resolves `TevrinDbContext` without registering a Git or LLM service (FR-431, FR-432).
- Given the repo after M83, then no test folder from before the rename exists and `prettyJson` and each formatter are defined once (FR-435, FR-437).

### 3.2 Engine projects (PR 2: M86–M88)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-440 | **Project kind.** `projects.kind` is `sdlc`, `engine` or `app` (§4.101). Existing rows become `sdlc`. `GET /api/projects` returns only `sdlc` unless `?kind=engine` is given; `kind=app` is never listed. `ProjectDto` carries `kind`. The SDLC run sync (`PipelineRunSyncInterceptor`) acts only on `sdlc` projects | backend + data |
| FR-441 | **Create an engine project.** `POST /api/engine-projects` takes `{ name, description?, source }`, where `source` is `{ type: "blank" }`, `{ type: "official", packId }` or `{ type: "import" }` followed by a pack upload (FR-462). It needs no idea and no repository, and creates no SDLC run. The creator is its Owner. A blank or imported project gets one user pack (FR-452). An official one is bound to that pack. Until PR 3 adds user packs, only `official` is accepted (`blank` and `import` give 400 `VALIDATION`) | backend + frontend |
| FR-442 | **Engine project settings.** The sections are General, Members, LLM, Notifications and Danger (delete), reusing the existing endpoints and components. Git, Stack and Deployment sections are absent | backend + frontend |
| FR-443 | **Kind rules on runs.** A non-SDLC pipeline starts only on an `engine` or `app` project whose pack owns it. The SDLC pipeline runs only on `sdlc` projects. Anything else gives 409 `PROJECT_KIND_MISMATCH`. Schedules and webhooks follow the same rule | backend |
| FR-444 | **Move existing non-SDLC runs.** A migration and a one-off job move each SDLC project's coach, careers, studio, forecasting and markets data into new engine projects (§4.102). Run ids, artefact ids, webhook ids and secrets, and schedule ids are kept, so webhook URLs keep working | backend + data |
| FR-445 | **Navigation and lists.** The workspace nav is Home, **Projects** (SDLC), **Engine projects**, **Marketplace**, **Apps**, Notifications, Gates, Connections (Marketplace and Apps appear in PR 5 and PR 6). `/engine` lists engine projects with search, sort, a pack-source filter (own, official) and pending-gate counts. `/projects` lists only SDLC projects. Home shows both, in separate sections. The ⌘K palette and breadcrumbs follow `nav-config.ts` | frontend |
| FR-446 | **Engine project pages**, built from `engine/pages/pipeline-view.tsx`: **Overview** (pack, latest runs, pending gates, next step), **Runs** (run list and switcher, the run graph of FR-450, summary, outcomes, stages, timeline, artefacts, prompt versions, feedback), **Replay**, **Project artifacts** and **Triggers**. The current run is in the URL (`/engine/{id}/runs/{runId}`). Start run and Submit input are as 0.8.0 | frontend |
| FR-447 | **Remove the SDLC Pipeline tab.** The nav item and the routes `/projects/{id}/pipeline` and `/pipeline/replay` are removed. An SDLC project whose runs were moved shows a dismissible notice on its Overview linking to the new engine projects | frontend |
| FR-448 | **Gate inbox for every kind.** `/gates` lists pending gates from SDLC projects, engine projects and the user's apps. Each row names its project or app and links to the run. The hard-coded `SDLC_PIPELINE_ID` branch for links is removed. App rows appear once app workspaces exist (PR 6) | backend + frontend |
| FR-449 | **Definition graph.** A pure function `DefinitionGraph.From(definition)` in `Tevrin.Engine.Domain` returns nodes (stages, gates, groups for parallel, fan-out, map, conversation and variants) and edges (success, reject, veto, route, invalid, follow-up) (§4.106). `GET /api/pipelines/{pipelineId}/definitions/{hash}/graph` returns it | backend |
| FR-450 | **Run graph.** The Runs page draws the FR-449 graph with `@xyflow/react`, laid out automatically, read-only. Each node shows its stage status (pending, active, completed, failed, vetoed, skipped — the stage table's words), iteration count and pending gate, and updates live. Selecting a node scrolls to its timeline entries and artefacts. The stage table stays as the keyboard and screen-reader alternative, and both show the same data. It works for every definition, official or user | frontend |
| FR-451 | **Official packs in engine projects.** An engine project created from an official pack offers that pack's pipelines in Start run and has no builder pages. Its pack page shows the pack's read-only graph, artefact schemas and gate descriptions | frontend |

**FR-440–FR-451 acceptance**
- Given a user, when they `POST /api/engine-projects` with `{ name: "Coach", source: { type: "official", packId: "coach" } }`, then 201, `kind` is `engine`, no SDLC run exists, and `GET /api/projects` doesn't list it while `?kind=engine` does (FR-440, FR-441).
- Given an SDLC project, when a Contributor starts `impulse-coach` on it, then 409 `PROJECT_KIND_MISMATCH`. Given an engine project bound to `coach`, then 201 (FR-443).
- Given §4.102's example, then after the migration the SDLC project has no non-SDLC runs, two engine projects exist with the same members, and `POST /api/hooks/pipelines/{webhookId}` with the old id and secret starts a run in the new engine project (FR-444).
- Given a run at a pending gate, then its node shows the gate, an Owner decides it on that page, and a Viewer sees no decide control (FR-446, FR-450).
- Given `forecast`'s definition, then `DefinitionGraph.From` returns a fan-out group holding its three forecaster branches with edges into the aggregating stage, and the endpoint returns the same graph for that hash (FR-449).
- Given the graph and the stage table for the §4.106 example, then both list the same stages with the same statuses, and every node is reachable by keyboard (FR-450).
- Given `/projects/{id}/pipeline`, then the app's not-found page renders, and `route-parity.test.ts` has no entry for it (FR-447).
- Given an engine project's settings, then the sections are General, Members, LLM, Notifications and Danger, and `/engine/{id}/settings/git` is not found (FR-442).
- Given a user with one SDLC and one engine project, then `/projects` lists only the first, `/engine` only the second, and Home shows each under its own heading (FR-445).
- Given pending gates in an SDLC project, an engine project and an app workspace, then `/gates` lists all three, each linking to its run page (FR-448).
- Given an engine project bound to `careers`, then Start run offers `job-application` and `job-digest`, and the nav has no Agents, Tools, Flows or Pipelines items (FR-451).

### 3.3 Pack builder (PR 3: M89–M92)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-452 | **User pack.** Each blank or imported engine project owns one pack: `title`, `slug` (unset until first publish), and its components. Component keys and limits are in §4.103. Every component edit uses the `xmin` token (409 `CONFLICT` on a stale write) | backend + data |
| FR-453 | **Agents.** An agent has `key`, `title`, `description`, a prompt (Markdown, with the engine's existing placeholders), an optional `model` preference and a list of the pack's tools it may call. Saving a changed prompt raises its prompt version by one, so prompt comparison keeps working. The Agents page lists agents, edits one, shows which pipelines use it, and previews the prompt with sample inputs. Upload: a `.md` file with front matter | backend + frontend |
| FR-454 | **Artefact templates.** A template has `key`, `title`, `format` (`json`, `markdown`, `text`), `approval`, `cascade`, `input`, `scope`, and for `json` a JSON Schema (draft 2020-12, as the engine checks today). For `markdown` it may have a skeleton the producing agent receives. The page offers a field-list schema builder with a raw JSON toggle, and checks a pasted sample against the schema. Upload: a `.schema.json` file | backend + frontend |
| FR-455 | **HTTP tools.** A tool has `key`, `title`, `description` (the text the model sees), an input JSON Schema, `method`, a URL template, headers that may use the pack's named secrets, and a `tier` (§4.107). **Pack secrets** are named values stored encrypted per pack, shown never, and replaced only by an Owner. Tools and data sources (FR-516) share them. The Tools page edits a tool and shows which agents may call it. Upload: a `.tool.json` file (without secret values). A secret's value is sent only to hosts an Owner has confirmed: setting a value confirms the hosts of the tools using it then, and a call to any other host is refused with `SECRET_REQUIRED` until an Owner confirms it | backend + frontend + data |
| FR-456 | **HTTP tool runtime.** One engine executor runs every user tool as an `IAgentTool`, under §4.107: HTTPS only, public addresses only, no redirects, time and size caps, tier rules and approval gates as 0.8.0 (FR-359 onwards), calls recorded redacted on the agent run. Tool responses reach the model in a delimited data block. Failures are tool results, not stage failures, except a blocked call | backend |
| FR-457 | **Test a tool.** `POST …/tools/{key}/test` runs one call with sample arguments under the same rules and returns status, duration, and the first 4,000 characters of the response, redacted. A `destructive` tool asks for confirmation in the UI first. Calls are rate-limited (10 per minute per user) and audited | backend + frontend |
| FR-458 | **Communication flows.** A flow is a named, reusable arrangement of agents: `conversation` (participants with roles, opener, `max_turns`, a stop phrase), `debate` (two or more parallel branches, joined), `ensemble` (fan-out to several agents in isolation, then an aggregating agent), `map` (one agent per item of an array, then an optional reducing agent) or `variants` (n drafts, picked by a gate or an agent). Each compiles to the matching 0.8.0 construct (§4.105). The Flows page edits a flow with a small diagram of who speaks to whom. Upload: a `.flow.yaml` file | backend + frontend |
| FR-459 | **Pipelines.** A pack has 1–5 pipelines. Each is stored as a **canvas document** (nodes, edges, positions, per-node settings; §4.106) in `canvas` mode, or as YAML text in `yaml` mode. A pipeline imported from YAML that the canvas can't express opens in `yaml` mode, with a read-only graph beside the text | backend + data |
| FR-460 | **Compile and validate.** `POST …/pipelines/{id}/validate` compiles the canvas document to a definition, runs the existing definition validator plus the user-pack rules (§4.105), and returns diagnostics `{ code, message, nodeId?, edgeId?, path }`. Compile is a pure function in `Tevrin.Engine.Domain`. A saved document may be invalid; a run or a publish needs zero errors | backend |
| FR-461 | **Canvas editor.** A palette (Agent, Gate, Flow, End) and the pack's agents, flows and artefact templates. Users drag nodes on, connect them, and edit the selected node in an inspector (agent, inputs, output artefact, validator agents and retry policy, veto, gate type, approval modes and description, tool policy). It has undo and redo, auto-layout, zoom, a minimap, autosave, and live diagnostics on nodes and edges. Everything the mouse does has a keyboard path, and an outline panel lists nodes and edges as text (§7) | frontend |
| FR-462 | **Import and export.** A pack exports as a `.zip` (`tevrin-pack.yaml` manifest, `agents/*.md`, `artifacts/*.schema.json`, `tools/*.tool.json`, `rules/*.rule.yaml`, `flows/*.flow.yaml`, `pipelines/*.pipeline.yaml`), without secret values. Import accepts that zip or single files, replaces components with the same key after a confirmation that lists them, and reports every problem at once. Limits and checks are in §4.103 | backend + frontend |
| FR-463 | **Pack snapshots.** A snapshot is the pack's behaviour as canonical JSON with a SHA-256 content hash (§4.104). Starting a draft run stores the current snapshot as a `draft` version if that hash isn't stored yet. Snapshots are immutable | backend + data |
| FR-464 | **Dynamic packs in the engine.** The pipeline registry gains a second source that reads pack versions from the database. A run of a user pack stores `pack_version_id`, and resolves its definition, prompts, schemas and tools from that version only. Loaded versions are cached by hash. Official packs resolve as before. A user pack can't shadow an official pipeline id, guard, handler or tool name | backend + data |
| FR-465 | **User-pack rules.** A user pack's definition may not name a guard or a handler, may call only its own tools, and stays within the limits of §4.105. Violations are `DEF_USER_PACK_*` diagnostics | backend |
| FR-466 | **Draft runs.** A Contributor starts a run of any valid pipeline of the draft pack in its engine project. Triggers, gates, feedback, outcomes and replay work as for official packs. Editing the pack never changes a run already started | backend + frontend |
| FR-467 | **Pack readiness.** `GET …/pack` returns, per pipeline, its error and warning counts, plus the components no pipeline uses and the secret names that tools or data sources use but that have no value. The engine project's Overview shows this as a checklist with links, and says whether the pack can run and whether it can be published | backend + frontend |

**FR-452–FR-467 acceptance**
- Given §4.106's canvas document, when it is validated, then the diagnostics are empty and the compiled definition equals the example's. Given the edge from `review` removed, then one diagnostic names node `review` (FR-460).
- Given a pipeline YAML using `routes`, when imported, then the pipeline is in `yaml` mode and its graph renders (FR-459).
- Given a draft run started at snapshot `A`, when an agent's prompt is edited and a second run started, then the first run still uses the old prompt, the second uses the new one, and the two runs pin different versions (FR-463, FR-464, FR-466).
- Given each row of §4.107's table, then the tool call has that outcome (FR-456).
- Given a tool with `tier: destructive`, when an agent calls it, then a `tool_approval` gate is raised and no request is sent until an Owner approves (FR-456).
- Given a stage naming `careers.cv-traceability` in a user pack, then `DEF_USER_PACK_CODE` at that stage (FR-465).
- Given an exported zip, when imported into a blank engine project, then the two packs' snapshot hashes are equal, and every tool has no secret values (FR-462, §4.104).
- Given a zip with a 3 MB file, an unknown file type and a path `../x`, then import returns three problems and changes nothing (FR-462, §4.103).
- Given two browsers editing one pipeline, when the second saves a stale document, then 409 `CONFLICT`, and the UI offers reload (FR-452).
- Given a Viewer, then every builder page is read-only and the Tools page shows no secret values or controls (FR-455).
- Given a pack with one valid pipeline, one pipeline with two errors, an unused agent and a tool that uses a `TOKEN` secret with no value, then the Overview checklist shows each of the four with a link, and says the pack can't be published (FR-467).
- Given an agent at prompt version 3, when its prompt text is saved changed, then it is version 4; saving only its title leaves it at 3 (FR-453).
- Given a `json` template whose schema requires `title`, when a sample without `title` is checked, then the page names the missing property; given an invalid schema, then saving gives 400 `VALIDATION` (FR-454).
- Given a tool test, then the response shows status and duration with secrets redacted, an audit event is written, and the eleventh test in a minute gets 429 `RATE_LIMITED` (FR-457).
- Given an `ensemble` flow of three agents and an aggregator placed on the canvas, then the compiled definition has a `fan_out` stage with those three agents followed by an agent stage with `aggregate.from` naming it (FR-458, §4.105).
- Given the canvas with keyboard only, when a user adds an Agent node, connects it to a Gate node and undoes the connection, then the outline panel lists the same nodes and edges after each step (FR-461).

### 3.4 Auth server and developer apps (PR 5: M99–M100)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-468 | **The auth host.** A new ASP.NET project `Tevrin.Auth` runs OpenIddict Server (§8.1). It serves `GET /.well-known/openid-configuration`, `GET /.well-known/jwks`, `POST /connect/token`, `POST /connect/register` (FR-474) and the health endpoints. Only the **client credentials** grant is enabled. Authorization, device, userinfo, end-session, introspection and revocation endpoints are off. The issuer is the configured public URL (`Auth:Issuer`), never inferred from the request | backend |
| FR-469 | **Tokens and keys.** Access tokens are signed JWTs (`at+jwt`), not encrypted, valid for 30 minutes, with `iss`, `aud` = the consumer API's resource (`Auth:ConsumerAudience`), `client_id`, `scope` and `jti`. Signing and encryption certificates load from configuration (`Auth:SigningCertificates[]`, `Auth:EncryptionCertificates[]`, PFX in base64 with a password). Several may be listed, for rotation (§8.1). Development and the E2E mode use ephemeral keys; any other environment **fails to start** without a certificate | backend + deploy |
| FR-470 | **Scopes at the token endpoint.** Each pack has one OpenIddict scope, `pack:<slug>` (§4.109), whose resource is the consumer API. A client may request only scopes it has permission for. A request naming an unknown scope **or** one the client lacks gets 400 `invalid_scope` with the same description, so a private pack's existence doesn't leak. A request with no `scope` gets a token with no pack scopes. Worked examples: §4.110 | backend |
| FR-471 | **OpenIddict store.** The OpenIddict entities use `Guid` keys and live in `TevrinDbContext` as `openiddict_applications`, `openiddict_authorizations`, `openiddict_scopes` and `openiddict_tokens`, with snake_case columns, added by one migration. A hosted service in `auth` prunes tokens and authorizations older than 14 days, once a day | backend + data |
| FR-472 | **Developer apps.** `POST/GET/PATCH/DELETE /api/apps…` manage a user's apps: `name` (unique per owner), `description`, `websiteUrl?`. Creating one creates the OpenIddict application (confidential, client credentials) in the same transaction and returns `clientId` and, once, `clientSecret`. A user has at most 20 apps. Deleting an app removes its client and access grants; its runs stay until the workspaces are deleted (§4.112) | backend + data |
| FR-473 | **Credentials.** The client secret is shown once and stored only as OpenIddict's hash. `POST /api/apps/{id}/secret` replaces it at once (the old secret stops working). `POST /api/apps/{id}/disable` and `/enable` switch the app: a disabled app gets `invalid_client` at the token endpoint and 403 `APP_DISABLED` at the consumer API. These routes need a browser session, not a PAT | backend |
| FR-474 | **Dynamic client registration.** `POST /connect/register` on `auth` implements RFC 7591 for one profile: `grant_types: ["client_credentials"]`, `token_endpoint_auth_method` `client_secret_basic` or `client_secret_post`, `client_name` required, `client_uri?`. It needs an **initial access token** as a Bearer token (FR-475). It creates the same app and client as FR-472, owned by the token's user, and returns 201 with `client_id`, `client_secret`, `client_id_issued_at`, `client_secret_expires_at: 0` and the metadata. Other metadata (`redirect_uris`, `response_types`, other grants) gives 400 `invalid_client_metadata`. So does a registration that would pass the user's 20-app limit or reuse one of their app names; a refused registration leaves the token unused. The discovery document lists `registration_endpoint`. OpenIddict has no built-in registration (§8.1), so this endpoint is ours and calls `IOpenIddictApplicationManager` | backend |
| FR-475 | **Initial access tokens.** `POST /api/apps/initial-access-tokens` (browser session) returns `tevrin_iat_…` once. It is stored as a SHA-256 hash, valid for 1 hour and for **one** registration. A user has at most 5 unused, unexpired ones | backend + data |
| FR-476 | **Apps pages.** `/apps` lists the user's apps with status, workflow count and last use. `/apps/new` creates one and shows the credentials once, with copy buttons and a warning that the secret won't be shown again. `/apps/{id}` shows the client id, the token endpoint, the consumer API base URL, a ready-to-run token request, rotate, disable and delete. A panel creates an initial access token and shows the registration request | frontend |
| FR-477 | **Auth host hardening.** Rate limits per IP and per client on `/connect/token` (30 per minute) and `/connect/register` (10 per hour). Failed client authentication, registrations, secret rotations and disables write audit events. No request body or secret is logged. Responses carry `Cache-Control: no-store`. The host uses no cookies and no Data Protection keys | backend |
| FR-478 | **Run and deploy the auth host.** One backend image serves all hosts, chosen by `TEVRIN_HOST` (`api`, `auth`, `consumer`) in `entrypoint.sh`; unset means `api`. Dev port 5081. Kubernetes: an `auth` Deployment and a LoadBalancer Service on `localhost:8081`. Railway: an `auth` service with a public domain, no volume, readiness on `/health/ready`, and the certificate variables. `deploy.yml` deploys it after `api`, checks that `auth` **has** a public domain and `api` still has none, and the smoke test fetches the discovery document and checks its `issuer`. CI's image job smoke-tests the `auth` mode | deploy + CI |

**FR-468–FR-478 acceptance**
- Given `GET https://<auth>/.well-known/openid-configuration`, then `issuer` equals `Auth:Issuer`, `grant_types_supported` is `["client_credentials"]`, and `registration_endpoint` and `jwks_uri` are present (FR-468, FR-474).
- Given `ASPNETCORE_ENVIRONMENT=Production` and no signing certificate, when `auth` starts, then it exits non-zero with one log line naming `Auth:SigningCertificates` (FR-469).
- Given a new app, when its credentials request a token with no scope, then 200 and a JWT whose `aud` is the consumer audience and whose lifetime is 1,800 s (FR-469).
- Given each row of §4.110, then the token endpoint answers as listed (FR-470).
- Given a user with 20 apps, when they create another, then 409 `LIMIT_EXCEEDED`; given a second app with the first one's name, then 409 `CONFLICT`; given an app deleted, then its client id gets `invalid_client` (FR-472).
- Given a rotated secret, then the old secret gets 401 `invalid_client` and the new one 200 (FR-473).
- Given a valid initial access token, when `POST /connect/register` is called twice with it, then the first is 201 and the second is 401 `invalid_token`, and one app exists (FR-474, FR-475).
- Given a registration body with `redirect_uris`, then 400 `invalid_client_metadata` and no app is created (FR-474).
- Given a PAT, when it calls `POST /api/apps/{id}/secret`, then 403 `FORBIDDEN` (FR-473).
- Given the deployed preview, then `api` has no public domain and `auth` answers the discovery request over HTTPS (FR-478).
- Given the FR-471 migration, then its tables are named `openiddict_*` with snake_case columns, and tokens older than 14 days are gone after the pruning service runs (FR-471).
- Given `/apps/new`, when an app is created, then the secret is shown once with a copy button, and reloading `/apps/{id}` shows the client id but never the secret (FR-476).
- Given 31 token requests from one client in a minute, then the last gets 429; given a failed client authentication, then an audit event is written and no log line contains the secret (FR-477).

### 3.5 Marketplace and access (PR 6: M101–M102)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-479 | **Publish a version.** An Owner publishes the current draft as version `x.y.z` with release notes. The version must be semver and greater than every published version of the pack (`VERSION_INVALID`, `VERSION_NOT_GREATER`), every pipeline must validate (`PACK_INVALID`), and the content hash must differ from the latest published version (`CONFLICT`). The first publish sets the pack's `slug` (§4.103), which never changes after. A published version is immutable | backend + data |
| FR-480 | **Listing.** A pack has one listing: `visibility` (`public` or `private`), `summary` (≤ 160 characters), `description` (Markdown, ≤ 10,000), up to 5 tags, and `status` (`listed`, `unlisted`, `withdrawn`). Unlisted hides it from browsing and from new access requests; existing access keeps working. The listing page shows, from the latest version and without the publisher writing it: the pipelines, each input's schema, the gates, the scope name, and **the hosts its tools and data sources call** | backend + frontend + data |
| FR-481 | **Withdraw.** An Owner (or an admin) withdraws a pack, or one version. A withdrawn pack is hidden, refuses new runs (409 `PACK_VERSION_UNAVAILABLE`) and every app's access to it stops (403 `ACCESS_REVOKED`). A withdrawn version refuses new runs of that version. Active runs finish. Withdrawing a pack can be undone by its Owner; app access then has to be requested again | backend |
| FR-482 | **Private invite list.** A private listing has up to 200 invited email addresses. Matching is in §4.108. Adding or removing an address takes effect at once: removing one stops that account's apps' access to the pack (`ACCESS_REVOKED`). Invited addresses are visible only to the pack's Owners. No email is sent in 1.0.0 unless SMTP is configured, in which case the invite sends one notification with the listing link | backend + frontend + data |
| FR-483 | **Verified email.** An account's email is verified when it signed in through GitHub, GitLab or Bitbucket (as today), when it confirms a link sent by `POST /api/auth/verify-email` (needs SMTP), or when an admin marks it verified. The Account page shows the state and the action. Only verified emails match an invite | backend + frontend |
| FR-484 | **Official packs in the marketplace.** At start-up, `api` makes sure each official pack has a `packs` row (`kind = official`, slug = its pack id), a scope `pack:<id>`, and a public listing published by "Tevrin" at the product version. The sync is idempotent. An admin can unlist one per instance (for example `markets` with no Alpaca keys) | backend |
| FR-485 | **Marketplace pages.** `/marketplace` lists the packs the user may see, with search over title, summary and tags, filters (official, public, private-invited, tag) and paging. `/marketplace/{slug}` shows the FR-480 detail, the versions with notes, and a **Use in an app** panel: pick one of your apps, request access, then see the exact token and start-run requests filled in for that app and pack | frontend |
| FR-486 | **Request access.** `POST /api/apps/{appId}/access` with `{ packSlug }` grants the app the pack's scope at once when the app's owner may see the listing (§4.108) and the listing is `listed`. It adds the `scp:pack:<slug>` permission to the client and records the grant. An app holds at most 50 active grants. Repeating the request is a no-op (200). A blocked app gets 403 `ACCESS_BLOCKED` | backend + data |
| FR-487 | **Remove, block and unblock.** The app's owner removes a grant (`DELETE /api/apps/{appId}/access/{slug}`), and may request it again. The pack's Owner blocks an app (the grant ends and new requests are refused) and may unblock it. The state machine is §4.109. Every change removes or restores the client's scope permission in the same transaction, and takes effect at the consumer API on the next request (§4.111) | backend |
| FR-488 | **Publisher's view.** The engine project's **Publish** page shows versions, the listing, the invite list, and the apps with access: app name, owner display name, granted date, state, and run counts for the last 30 days per version. It shows **no** run content, inputs, subjects or consumer secret values | backend + frontend |

**FR-479–FR-488 acceptance**
- Given a pack at `1.2.0`, when `1.2.0` or `1.1.9` is published, then 409 `VERSION_NOT_GREATER`; `1.2` gives 400 `VERSION_INVALID`; an unchanged draft as `1.3.0` gives 409 `CONFLICT` (FR-479).
- Given a first publish with slug `acme-triage`, then scope `pack:acme-triage` exists, and a later attempt to change the slug gives 400 `VALIDATION` (FR-479, §4.109).
- Given each row of §4.108's table, then the listing is visible or 404 as listed, and an access request is granted or refused as listed (FR-482, FR-486).
- Given an app with access, when the pack's Owner removes the app owner's email from the invite list, then the app's next consumer API call gets 403 `ACCESS_REVOKED`, and its next token request for that scope gets `invalid_scope` (FR-482, FR-487).
- Given a pack whose tool calls `https://api.acme.test/…`, then its listing shows "Sends data to: api.acme.test" (FR-480).
- Given a withdrawn pack with an active run, then the run completes, and a new run gives 409 `PACK_VERSION_UNAVAILABLE` (FR-481).
- Given a fresh database, when `api` starts twice, then five official listings and five scopes exist, once each (FR-484).
- Given a password account with an unverified email that is on an invite list, then the private listing is 404 until the email is verified (FR-483, §4.108).
- Given the Publish page, then no response it loads contains a run id, an input or a subject key of a consumer app (FR-488).
- Given `/marketplace` searched for a tag, then only visible listings with that tag are shown; given the **Use in an app** panel after access is granted, then its snippets contain that app's client id and the pack's scope and no secret (FR-485).

### 3.6 Consumer API and app runs (PR 6: M103–M104)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-489 | **The consumer host.** A new ASP.NET project `Tevrin.ConsumerApi` serves `/v1/*` and the health endpoints. It validates access tokens locally with OpenIddict Validation: issuer `Auth:Issuer`, signing keys from the auth host's JWKS (fetched over the private network where there is one, cached, refreshed on an unknown key id), audience `Auth:ConsumerAudience`. It accepts **only** those tokens: no cookie, no PAT. It registers the official packs (FR-433) and the dynamic pack source (FR-464) so it can validate inputs, but runs **no job worker** | backend |
| FR-490 | **Authorisation.** Every request is decided by §4.111, in that order: token, app state, pack visibility, scope, grant. The decision is a pure function with the table as its tests. Scope and grant are both required: the token must carry `pack:<slug>`, and the grant must be active in the database at request time, so removal doesn't wait for token expiry | backend |
| FR-491 | **Discover.** `GET /v1/workflows` lists the packs the app has active access to. `GET /v1/workflows/{slug}` returns the pack's title, latest and available versions, and per pipeline: id, title, triggers, approval modes, the inputs with their JSON Schemas, the gates with descriptions, the output artefacts, and the workflow's secrets that a consumer may or must provide, each with its description, the hosts it is sent to and whether this app has set it (never a value). `?version=` selects a version | backend |
| FR-492 | **Start a run.** `POST /v1/workflows/{slug}/runs` takes `{ pipeline, inputs?, approvalMode?, subject?, version? }`. It resolves the app workspace for the subject (§4.112), creating it on first use, checks inputs against the schemas (400 `INPUT_INVALID`), and starts the run on the newest published version unless `version` is given. It honours `Idempotency-Key` (§4.113) and the limits of §4.113. It returns 201 with the run and a `Location` header | backend + data |
| FR-493 | **Read runs.** `GET /v1/workflows/{slug}/runs` (filters `subject`, `status`, `pipeline`; cursor paging, newest first), `GET /v1/runs/{runId}`, `/stages`, `/timeline`, `/artifacts`, `/artifacts/{key}/versions/{version}` and `/outcomes`. The DTOs are the engine's, minus host-only fields. Agent prompts and tool request details are **not** returned: timeline entries of agent runs carry status, timings and the output artefact reference only | backend |
| FR-494 | **Act on runs.** `GET /v1/runs/{runId}/gates`; `POST /v1/runs/{runId}/gates/{gateId}/approve` and `/reject` with `{ comment?, choice? }`; `POST /v1/runs/{runId}/inputs/{artifactKey}`; `POST /v1/runs/{runId}/cancel`; `POST /v1/runs/{runId}/outcomes`. A gate decided through the API records the actor as `app:<clientId>` and an optional `decidedBy` label the app supplies (≤ 200 characters) | backend |
| FR-495 | **Errors and limits.** Errors are ProblemDetails with `errorCode` (§6). 401 and 403 carry `WWW-Authenticate: Bearer` with `error="invalid_token"` or `error="insufficient_scope", scope="pack:<slug>"` (RFC 6750). Rate limits and quotas (§4.113) answer 429 with `Retry-After`. Request bodies are capped at 1 MB | backend |
| FR-496 | **Contract.** The consumer API's OpenAPI document is generated at build to `backend/openapi/consumer-api.json`, committed, checked by `check-generated.sh`, and has a `clientCredentials` security scheme naming the token URL. Changes after 1.0.0 are additive within `/v1` | backend + CI |
| FR-497 | **LLM binding for app runs.** An app has an LLM binding (provider, model, and one of the owner's LLM connections), set on the app's Settings page. Runs in the app's workspaces use it. With no usable binding, a start is refused with 409 `PROVIDER_NOT_CONFIGURED`. The publisher's keys are never used (§4.115) | backend + frontend + data |
| FR-498 | **App webhooks.** An app may register up to 5 HTTPS webhook URLs with a signing secret and chosen events (§4.114). Deliveries are jobs sent by `api`, signed with the 0.8.0 scheme (`X-Tevrin-Signature: t=…,v1=…`), retried 5 times with back-off, and listed with their status on the app's Webhooks page. URLs obey the SSRF rules of §4.107. Secrets rotate with a 24-hour overlap, as pipeline webhooks do | backend + frontend + data |
| FR-499 | **Live updates across hosts.** A write made by `consumer-api` (a started run, a decided gate) reaches browsers connected to `api`: hosts other than `api` publish project events with PostgreSQL `NOTIFY` on channel `tevrin_live` (ids only, under 1 KB), and `api` listens and relays them to its SignalR groups. No broker is added (§10 D1 stays) | backend |
| FR-500 | **App runs in Tevrin.** `/apps/{id}/runs` lists the app's runs across workflows and subjects, with filters (workflow, version, subject, status, date) and paging. `/apps/{id}/runs/{runId}` shows the run graph, timeline, artefacts and outcomes with the same components as engine projects, and lets the owner decide gates, submit inputs and cancel. `/apps/{id}/access` lists grants with their state and a remove control. Prompts stay hidden for packs the owner didn't publish | frontend + backend |
| FR-501 | **Run and deploy the consumer host.** `TEVRIN_HOST=consumer`, dev port 5082. Kubernetes: a `consumer-api` Deployment and a LoadBalancer Service on `localhost:8082`. Railway: a `consumer-api` service with a public domain, no volume, and `Auth__Issuer`, `Auth__ConsumerAudience` and the database variables. `deploy.yml` deploys it last, and the smoke test runs §3.7's quick-start against it with a seeded pack on `preview`. CI's image job smoke-tests the `consumer` mode, and an E2E spec runs the whole path on the Fake provider | deploy + CI |
| FR-502 | **Host boundaries.** Architecture tests check: `Tevrin.Auth` and `Tevrin.ConsumerApi` don't reference `Tevrin.Api`; `Tevrin.Auth` references no `Tevrin.Engine.*` or `Tevrin.Pack.*`; both use only the `Persistence` and `Security` namespaces of `Tevrin.Infrastructure`; neither uses Data Protection; `Tevrin.Api` maps no `/v1` or `/connect` route. The earlier engine and pack rules stay | backend |

**FR-489–FR-502 acceptance**
- Given each row of §4.111, then the consumer API answers with that status, `errorCode` and `WWW-Authenticate` value (FR-490, FR-495).
- Given a token with `pack:acme-triage` and an app with access to `coach`, when it starts a run of `coach`'s pipeline, then 403 `INSUFFICIENT_SCOPE` and no run or workspace is created; an app never granted `coach` gets 404 instead, as §4.111's example (FR-490).
- Given a `tevrin_pat_` token or a `tevrin.auth` cookie, when it calls `/v1/workflows`, then 401. Given an OAuth access token, when it calls `/api/auth/me` on `api`, then 401 (FR-489).
- Given §4.112's example, then two workspaces exist, and a run listed with `subject=u-17` doesn't include `u-18`'s (FR-492, FR-493).
- Given §4.113's examples, then the replayed request returns the first run with `Idempotency-Replayed: true`, the changed body gets 409 `IDEMPOTENCY_CONFLICT`, and the eleventh active run gets 429 `QUOTA_EXCEEDED` (FR-492).
- Given a run paused at a gate, when the app approves it with `decidedBy: "sam@acme.test"`, then the run continues, the gate's actor is `app:<clientId>`, and the owner's Tevrin page shows the decision and label (FR-494, FR-500).
- Given an app with no LLM binding, when it starts a run, then 409 `PROVIDER_NOT_CONFIGURED` and no run exists (FR-497).
- Given a subscribed webhook, when a run completes, then one `run.completed` delivery arrives whose signature verifies with `PipelineWebhookSignature.Verify` (FR-498, §4.114).
- Given an owner's browser on `/apps/{id}/runs/{runId}`, when the app approves a gate through the API, then the page updates without a reload (FR-499).
- Given `GET /v1/runs/{runId}/timeline` for a pack the app's owner didn't publish, then no entry contains prompt text or a tool URL (FR-493).
- Given the E2E spec, then it registers an app, requests access, gets a token, starts a run, approves a gate through the API and reads the artefact (FR-501).
- Given `GET /v1/workflows/acme-triage`, then it returns each pipeline's input schemas, gates and output artefacts for the latest version, and `?version=1.0.0` returns that version's (FR-491).
- Given a `/v1` route added without rebuilding, then `check-generated.sh` fails on `consumer-api.json` (FR-496).
- Given a reference from `Tevrin.ConsumerApi` to `Tevrin.Api`, or a `/v1` route mapped in `Tevrin.Api`, then an architecture test fails (FR-502).

### 3.7 Docs and release (PR 6: M105; release PR: M117)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-503 | **Integration guide** (`docs/guides/integrate-a-workflow.md`): register an app (UI and `POST /connect/register`), request access, get a token (`curl`, C#, TypeScript and Python), start a run, poll or receive webhooks and verify the signature, decide a gate, read artefacts, handle each §6 error, rotate a secret, and use `subject`. Every request in it is run by the FR-501 smoke test or E2E spec, so it can't go stale | docs |
| FR-504 | **API and auth reference.** `docs/reference/consumer-api.md` is generated from `consumer-api.json` (routes, schemas, errors). `docs/reference/oauth.md` lists the endpoints, the grant, token claims, scopes, the registration profile, limits and lifetimes | docs + CI |
| FR-505 | **Builder and marketplace guides**: engine projects, building a pack (agents, artefact templates, tools with the security rules, flows, the canvas), running and reviewing, publishing, private invites. `docs/guides/pipelines-and-packs.md` is updated. The five pack guides say "create an engine project from the pack" | docs |
| FR-506 | **Architecture and operations.** `docs/reference/architecture.md` and the README carry the §9 diagrams. `docs/operations/` gains pages for the auth host (certificates, rotation), the consumer host, and **Upgrading to 1.0.0** (the move of runs, the removed Pipeline tab, new services, variables and domains). `deploy/railway/variables.md` and `secrets.env.example` list the new variables | docs + deploy |
| FR-507 | **Sample app.** `examples/consumer-app/` is a small Node script that runs the guide's flow from environment variables. It replaces nothing and has no secrets | docs |
| FR-508 | **Release 1.0.0** as CLAUDE.md "Releases": the changelog date, SPEC/PROGRESS moved to `docs/1.0.0/`, the Versions row, `docs/history/1.0.0.md` | docs + deploy |

**FR-503–FR-508 acceptance**
- Given the guide's quick start, when its commands run against a local stack with a seeded pack, then each returns the status the guide states (FR-503).
- Given a route added to the consumer API without regenerating the reference, then CI fails (FR-504).
- Given the docs build, then html-proofer passes and the architecture page renders the §9 diagrams (FR-505, FR-506).
- Given `examples/consumer-app` with the four environment variables set, when it runs against a local stack, then it prints the completed run's artefact and exits 0 (FR-507).
- Given the release PR, then `check-version.sh 1.0.0` passes and `docs/1.0.0/SPEC.md` exists with no root `SPEC.md` (FR-508).

### 3.8 Rules, formulas and data sources (PR 4: M93–M98)

Rules are generic engine features. Each is tested on an engine fixture before any pack uses it. New definition fields are left out of the canonical JSON when unused, so existing hashes don't change.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-509 | **Inputs from the engine.** A rule, and a compiled guard or handler, declares named inputs (§4.120): the stage `output`; an artefact of the run (`current`, `pinned` for a project-scope artefact, or `all` versions); a `from_runs` list; the `aggregate` branch outputs; the run's `outcomes`; `run` (`id`, `startedAt`); and `now`. The engine resolves them and passes them in one fact, for `validate`, `requires`, `veto`, `stop`, `aggregate.disagreement` and handler stages alike. "Current" means what the five host `*InputsSource` classes mean today: the newest version with no variant or item index, not superseded, invalidated, rejected or corrupted, that passes the integrity check. A missing optional input is `null`; a missing required one fails the stage with `SOURCE_ARTIFACT_MISSING` | backend |
| FR-510 | **Formula language.** `Tevrin.Engine.Domain` gains a pure parser and evaluator for the language of §4.117: decimal arithmetic, comparisons, null-safe field access, list and map literals, conditionals, and the list macros `all`, `exists`, `map`, `filter`. It has no loops, assignments, user functions or recursion, and it enforces the step, depth and size limits of §4.117. It adds no package (§8.2) | backend |
| FR-511 | **Function catalogue.** Formulas call only the built-in functions of §4.118 (numbers, lists, text, dates, JSON). The text functions are the ones four packs copy today (the §4.80 number reader, the §4.89 normaliser, the §4.90 window exception), moved into the engine once. A function's behaviour never changes after release: a different behaviour is a new function name | backend |
| FR-512 | **Check kinds.** A check rule holds an ordered list of checks, each of a kind from §4.119: `require`, `each`, `references`, `unique`, `quote_in_source`, `numbers_grounded`, `banned_phrases`, `length`. A check has an optional `id` (such as `T5`), a `when` condition and a message template. Findings come out in check order, then document order, as plain strings in today's form `<id>: <message>` | backend |
| FR-513 | **Rules in a pack.** Rules are a component of a user pack (`key`, `type`, `title`, `definition`, examples), with the same CRUD, limits, conflict handling, usage listing, upload (`.rule.yaml`), export and snapshot rules as the other components. A stage names one with `rule:` wherever a guard is allowed, and with `compute:` or `fetch:` where a handler is (§4.120). The canvas inspector offers the pack's check rules for a node's validation, requirements and veto, and the palette gains **Compute** and **Data source** nodes | backend + frontend + data |
| FR-514 | **Examples and the rule tester.** A rule holds up to 20 examples: named sample inputs with the expected findings (or expected output). The Rules page runs a rule on pasted or saved samples and shows the findings, the computed output, each formula's value and any formula error with its position. `POST …/rules/{key}/test` does the same. Validation runs every example: a failing one is the diagnostic `RULE_EXAMPLE_FAILED`, so the pack can't run or be published until the rule and its examples agree | backend + frontend |
| FR-515 | **Computations.** A `compute` rule builds a JSON artefact from formulas, with keys written in declared order (§4.120). It may declare `fail_when` (a condition with a message), `wait_when` (so a follow-up stage waits, as a handler returning `Waiting` does) and `outcomes` (metric, value formula, optional `when`), which the engine records as FR-395 does and skips for a metric that already has a current score. It runs as a handler stage, a follow-up stage, or a map item or reduce step | backend |
| FR-516 | **Data sources.** A `fetch` rule declares up to 3 HTTPS `GET` requests, made in order, each able to use the responses before it: a URL template filled from formulas, headers that may use pack secrets, and the statuses that mean "not found". An optional `shape` turns the responses into the stage's output artefact. Requests obey the address, redirect and secret rules of §4.107, with a 10 s timeout, 2 retries on a timeout or 5xx, and a 2 MB response cap. A fetch needs no approval, because it only reads. Failures are the stage errors `FETCH_NOT_FOUND` and `FETCH_UNAVAILABLE`, or `TOOL_CALL_BLOCKED`. A pipeline has at most 10 fetch stages | backend |
| FR-517 | **Official secrets and error codes.** An official pack's data sources take their secret values from instance configuration (`Packs:Official:<packId>:Secrets:<NAME>`). The existing `MarketData:Alpaca:*` and `MarketData:Polymarket:BaseUrl` settings keep their names and bind to them, so no deployed variable changes. An official definition may map fetch failures to its own codes (`error_codes: { not_found, unavailable }`), so the desks keep `MARKET_DATA_NOT_FOUND` and `MARKET_DATA_UNAVAILABLE`. A user pack may not (`DEF_USER_PACK_FIELD`) | backend + deploy |
| FR-518 | **Convert the official packs.** Each guard and handler of the five packs is handled as §4.121 says: **Convert** items become rules in the pack's embedded resources; **Try** items are converted and kept only if they pass the parity rule; **Stay** items remain compiled, and read their inputs through FR-509. Every `*InputsSource` class in `Tevrin.Packs.Hosting` that no compiled item still needs is deleted, as are the packs' copies of the text code. Each converted pipeline's definition `version` goes up by one. PROGRESS.md records the outcome of every item | backend |
| FR-519 | **Old runs keep working.** An official pack declares aliases from each 0.9.0 guard or handler name it converted to the rule that replaced it. A run pinned to a 0.9.0 definition resolves those names through the aliases, so it isn't `DEFINITION_UNAVAILABLE`, and its follow-ups (forecast resolution up to 400 days, grades up to 45) finish under the new rules | backend |
| FR-520 | **Catalogue endpoint and docs.** `GET /api/rules/catalogue` returns every check kind and function with its parameters, description and an example, generated from the code's own metadata. The Rules editor uses it for completion and inline help, and `docs/reference/rules.md` is generated from it in CI. A guide, `docs/guides/rules-and-formulas.md`, builds one check, one computation and one data source step by step | backend + frontend + docs |
| FR-521 | **Safety of rules.** A rule evaluation is bounded (§4.117) and cancellable. `matches` uses the non-backtracking regex engine with a 500-character pattern cap and a 100 ms timeout. Formula errors are findings or stage errors, never unhandled exceptions. Rule inputs are data: nothing in an artefact can change which rule runs. Counters record evaluations, findings, limit hits and fetch outcomes per pack | backend |

**FR-509–FR-521 acceptance**
- Given a `veto` rule that declares `{ profile: { artifact: search_profile, version: pinned } }`, then it receives the pinned version; given no version is pinned and the input is optional, then `profile` is `null` (FR-509).
- Given each row of §4.117's table, then the formula has that value or error (FR-510).
- Given each row of §4.118's examples, then the function returns that value; given a formula calling `eval(…)`, then `FORMULA_UNKNOWN_NAME` when the rule is saved (FR-511).
- Given §4.119's example rule and its three sample scripts, then the findings are exactly those listed, in that order (FR-512).
- Given a stage with `validate: [{ rule: citations }]` whose rule returns findings on attempt 1, then no validator agent runs for attempt 1 and the findings are the retry feedback, as FR-377 does for guards (FR-513).
- Given a rule with an example expecting no findings, when the rule is edited so that the example now yields one, then validation reports `RULE_EXAMPLE_FAILED` naming the rule and example, and a publish gives 409 `PACK_INVALID` (FR-514).
- Given §4.120's `fit-score` computation and 0.9.0 §4.79's worked example, then the artefact's bytes equal those `careers.fit-score` writes today (FR-515).
- Given a follow-up `compute` whose `wait_when` is true, then the check records `Waiting` and no outcomes; when it becomes false, then the declared outcomes are recorded once, and a metric with a current score is skipped (FR-515).
- Given a data source whose URL resolves to `10.0.0.5`, then the stage fails with `TOOL_CALL_BLOCKED` and no request is sent; given a 404 listed as not found, then `FETCH_NOT_FOUND`; given three timeouts, then `FETCH_UNAVAILABLE` after 2 retries (FR-516).
- Given the forecasting desk after conversion and an unknown market slug, then the stage error is still `MARKET_DATA_NOT_FOUND`; given a user pack with `error_codes`, then `DEF_USER_PACK_FIELD` (FR-517).
- Given a **Convert** item that met the parity rule on every input a run can produce (D-1.0.0-58), then no class implements its old name, and its existing unit, integration and golden tests pass with their assertions unchanged (§4.121). Given a **Try** item that failed parity, then it is still compiled and PROGRESS.md says which test differed (FR-518).
- Given a `forecast` run started on 0.9.0 and waiting on its daily `resolve` check, when 1.0.0 is deployed, then the next check runs through the alias and records the same outcomes the compiled handler would have (FR-519).
- Given a function added to the catalogue without regenerating `docs/reference/rules.md`, then CI fails (FR-520).
- Given `matches(text, "(a+)+$")` on a long run of `a`, then it returns within the timeout or reports `FORMULA_LIMIT`, and the job worker isn't blocked (FR-521).

### 3.9 Consumer-supplied secrets (PR 6: M101–M103)

A pack's tools and data sources may need credentials. Until now the publisher's were used for every run. These requirements let a consumer bring their own, and let a publisher require that (D-1.0.0-47).

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-522 | **Who provides a secret.** Each pack secret has a `description` and `provided_by`: `publisher` (the default: the publisher's value is used for every run), `either` (a consumer's value is used when they have given one, else the publisher's) or `consumer` (a consumer must give their own; the publisher's value is used only for runs in the publisher's own engine project). An Owner sets it on the Tools or Rules page and on the Publish page. `name`, `description` and `provided_by` are part of the snapshot, so a published version fixes them. A secret used as a data source's `base` must be `publisher`. The marketplace listing shows, per secret, who provides it and the hosts it is sent to | backend + frontend + data |
| FR-523 | **A consumer's values.** On an app's Access page, the owner sees each granted workflow's `either` and `consumer` secrets with their description, the hosts the latest version sends them to, and a state: not set, set (last 4 characters), or needs confirming. They give, replace or remove a value, and in doing so confirm the hosts listed. Values are stored encrypted per (app, pack, name), are never shown again, and need a browser session. Removing access keeps the values, so re-requesting access doesn't lose them; deleting the app deletes them | backend + frontend + data |
| FR-524 | **Using the right value.** For a run in an app workspace, each secret resolves by §4.122. When a `consumer` secret that the run's version uses has no value, or a consumer's value isn't confirmed for a host that version sends it to, the start is refused with 409 `SECRET_REQUIRED` naming the secrets, and no run is created. Access is still granted without secrets, so the owner can read what is needed first. A secret's source (publisher or consumer) is recorded on each tool call and fetch, never its value | backend |

**FR-522–FR-524 acceptance**
- Given a pack secret `CRM_TOKEN` set to `consumer` with the publisher's own value, when the publisher runs the pack in its engine project, then the publisher's value is sent; when an app with no value starts a run, then 409 `SECRET_REQUIRED` listing `CRM_TOKEN`, and no request reaches the tool's host (FR-522, FR-524).
- Given each row of §4.122's table, then the value used, or the refusal, is as listed (FR-524).
- Given a secret used as a data source's `base`, when an Owner sets it to `consumer`, then 409 `CONFLICT` (FR-522).
- Given an app owner who sets `CRM_TOKEN`, then the Access page shows it as set with its last 4 characters, no API response contains the value, and the publisher's Publish page shows nothing about it (FR-523).
- Given a PAT, or a consumer API access token, when it tries to set a secret value, then 403 `FORBIDDEN` or 404, and nothing is stored (FR-523).
- Given a value confirmed for `api.acme.test`, when version 1.1.0 of the pack also sends `CRM_TOKEN` to `hooks.acme.test`, then a run on 1.1.0 is refused with `SECRET_REQUIRED` until the owner confirms the new host, while a run pinned to 1.0.0 still starts (FR-524).
- Given `GET /v1/workflows/acme-triage`, then it lists `CRM_TOKEN` as consumer-provided with its hosts and `set: false`, and no value (FR-491, FR-523).
- Given a run that used a consumer's value, then its recorded tool call shows `secret source: consumer` and `Authorization: [redacted]` (FR-524).

### 3.10 Markdown run inputs and Build projects (PR 7: M106–M107)

Added 2026-12-10 (Ben's additions, D-1.0.0-70).

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-525 | **Markdown run inputs in the UI.** Every dialog that collects a run input (Start run and Submit input) reads the artefact's `format` from the definition (`PipelineArtifactDefinitionDto.format`). A `markdown` input gets a Markdown editor: the label "<Title> (Markdown)", a plain textarea, "Upload a Markdown file" accepting `.md`, `.markdown` and `.txt` within the existing upload limit. The value is sent as a JSON string, which the backend already accepts (`RunInputs.Content`). No JSON parsing and no schema form apply to it. An empty input at start still means "supply it later". `json` inputs are unchanged. The one Markdown editor lives in `src/engine/schema-form` and replaces the copy in `project-artifacts/add-version-dialog.tsx`, so `InputEditor` takes a `format` | frontend |
| FR-526 | **Markdown inputs end to end.** Integration tests start a user-pack run whose Markdown input is given at start, and another whose input is submitted later, through `api` and through `consumer-api`. Each stores the text unchanged as version 1 of the artefact. A JSON object or array given for a Markdown input is 400 `INPUT_INVALID` ("The input must be a string of Markdown."). The triggers guide and the integration guide show a Markdown input as a JSON string (D-1.0.0-81) | backend + docs |
| FR-527 | **Build projects: names.** In the app, SDLC projects are called **Build projects**: the sidebar item, the list page's title, `h1` and document title ("Build projects"), the project-mode nav section ("Build project"), breadcrumbs, "New build project" (sidebar, ⌘K palette and the wizard's title), the wizard's "Create build project" button and error copy, Home's "Recent build projects" and its empty state, the project switcher, and the moved-runs notice. Engine projects keep their name. The API doesn't change: `kind` stays `sdlc` and routes stay `/api/projects`. Emails and notifications that name the kind say "build project" | frontend + backend (copy) |
| FR-528 | **Build projects: routes.** The app's SDLC pages move from `/projects…` to `/build…` (§4.124). `/projects`, `/projects/new` and every `/projects/{id}/…` page answer a permanent redirect (308) from the web server (`server.ts`, before Next) to the matching `/build` path, with the query string kept, so bookmarks, emails, notifications and links in Git-host pull requests keep working. Links that `api` builds (notifications, emails, gate links, PR bodies) use `/build/{id}/…`. `navigation.ts`, `route-parity.test.ts` and the E2E specs follow. `/api/projects…`, `/engine`, `/marketplace` and `/apps` are unchanged | frontend + backend |
| FR-529 | **Engine first.** The workspace nav is Home, **Engine projects**, **Build projects**, Marketplace, Apps, Notifications, Gates, Connections. Home shows Recent engine projects above Recent build projects, and the ⌘K palette lists "New engine project" before "New build project" (D-1.0.0-78). Amends FR-445's order | frontend |

**FR-525–FR-529 acceptance**
- Given a user pack whose `incident_notes` template is Markdown and a run input, when Start run opens, then it shows "Incident notes (Markdown)" with a text area and a Markdown upload, and starting with `# Incident notes` sends `inputs.incident_notes` as that string and gives 201 (FR-525).
- Given the same input left empty at start, when the run waits and the user submits Markdown in Submit input, then the run continues and the artefact's version 1 is the text exactly as typed (FR-525, FR-526).
- Given a JSON input, then the dialog is as before (FR-525).
- Given `POST /v1/workflows/{slug}/runs` with `inputs: { incident_notes: { "a": 1 } }`, then 400 `INPUT_INVALID`; with a string, then 201 (FR-526).
- Given the app, then the sidebar says "Build projects", `/build` has the `h1` and document title "Build projects · Tevrin", and no UI string says "SDLC project" (FR-527).
- Given `GET /projects/abc/artifacts?tab=history`, then 308 to `/build/abc/artifacts?tab=history`; given `/projectsx`, then no redirect; given `/api/projects`, then the API answers as before (FR-528, §4.124).
- Given a gate notification email sent after PR 7, then its link is `/build/{id}/…` (FR-528).
- Given the sidebar, then Engine projects is above Build projects, and Home shows engine projects first (FR-529).

### 3.11 Tevrin web signs in through the IdP (PR 8: M108–M110)

Added 2026-12-10 (D-1.0.0-71 to D-1.0.0-76). Tevrin web becomes an OpenID Connect client of `auth`. People sign in, create an account and sign out on `auth`. `api` runs the authorization code flow with PKCE as a confidential client and then sets the same `tevrin.auth` cookie as today, so every `/api` route, personal access tokens, SignalR and antiforgery are unchanged once signed in. The old password endpoints go. Developer apps keep client credentials only; "Sign in with Tevrin" for other clients stays in 1.1.0 (D-1.0.0-45, D-1.0.0-73). The flow is §4.123.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-530 | **Authorization code flow on `auth`.** `auth` enables `GET/POST /connect/authorize` and `GET/POST /connect/endsession`, the `authorization_code` grant with PKCE (`S256` only, always required), `response_type=code`, `response_mode=query`, and the scopes `openid`, `email` and `profile`. The identity token is signed with the existing signing certificates, lasts 5 minutes, and carries `sub` (the Tevrin user id), `email`, `email_verified`, `name`, `nonce`, `auth_time`, `amr` (`pwd` or `ext`) and `idp` (`local`, `github`, `gitlab:<instanceId>` or `bitbucket`). There are no refresh tokens, userinfo, implicit or hybrid flows. Any access token in the code response has no resource: `api` never accepts it, and `consumer-api` refuses it by audience. Discovery adds the two endpoints, `code`, `authorization_code` and `S256`. Only `tevrin-web` may use the code flow: a developer app gets `unauthorized_client`, and registration still refuses `redirect_uris` (FR-474 unchanged). Amends FR-468 | backend |
| FR-531 | **The `tevrin-web` client.** At start-up, under an advisory lock, `auth` creates or updates one OpenIddict application from configuration: `Auth:WebClient:ClientId` (default `tevrin-web`), `ClientSecret`, `RedirectUris[]` and `PostLogoutRedirectUris[]`. It is confidential, with consent type `implicit` (first party, so no consent screen), permission for the authorization, end-session and token endpoints, the code grant, `response_type=code` and the three scopes, and PKCE required. Redirect URIs match exactly. The client id is reserved: no app or registration can take it. Outside Development and the E2E mode, `auth` fails to start without the secret, or with a redirect URI that isn't https (loopback excepted) | backend + deploy |
| FR-532 | **Sign-in pages on `auth`.** `auth` serves server-rendered pages (Razor Pages, D-1.0.0-83) under `/account`: **Sign in** (`/account/signin`: email, password, a "Continue with …" button for each enabled Git host, "Create an account"), **Create an account** (`/account/register`: email, name, password), **Signed out** (`/account/signedout`) and **Error** (`/account/error`). They follow the 0.6.0 design system (logo, colours, Geist, light and dark by `prefers-color-scheme`) through one committed stylesheet. They need no JavaScript, meet WCAG 2.2 AA, work at 360 px, and post with antiforgery tokens. A page's `ReturnUrl` is used only when it is a local `/connect/authorize?…` URL; otherwise the page links to the web app. Copy for every state is in §7.2. The Git-host buttons come from `sign_in_providers`, which `api` writes at start-up and whenever an admin changes a Git host's sign-in settings: key, display name and start path, never secrets | backend |
| FR-533 | **Accounts on `auth`.** Sign-in and registration use ASP.NET Identity over the existing `users` tables, with today's rules: a password of 8 or more characters with a letter and a digit; lockout for 5 minutes after 10 failures; "the first account becomes Admin" under the advisory lock (FR-3); 5 sign-ins and 5 registrations a minute per IP; and the same generic "Email or password is incorrect." The account code moves from `Tevrin.Api/Auth/AccountService.cs` to `Tevrin.Platform`, so both hosts share it. A successful sign-in sets the IdP session cookie `tevrin.idp`: HttpOnly, Secure outside Development, SameSite=Lax, path `/`, 14 days sliding, with the security stamp checked every 30 minutes. Sign-in and registration write the same audit events as today. The development seed account (DevSeeder in `api`) signs in on `auth` | backend |
| FR-534 | **The auth host's key ring.** `auth` gets Data Protection for its cookie and antiforgery only. Its keys live in the table `auth_data_protection_keys` (application name `tevrin-auth`), protected at rest by the first `Auth:EncryptionCertificates` certificate outside Development and the E2E mode. `api`'s key ring (files on its volume) is untouched, so nothing it has encrypted changes (D-1.0.0-75). Amends FR-477's "no cookies and no Data Protection keys" | backend + data |
| FR-535 | **`api` as the OIDC client.** `GET /api/auth/signin?returnUrl=&prompt=` (anonymous) starts the OpenID Connect handler with:<br>• authority `Auth:Issuer`, and metadata from `Auth:MetadataAddress` as in D-1.0.0-63<br>• client `tevrin-web` and its secret<br>• PKCE, `response_mode=query` and the scopes `openid email profile`<br>• the redirect URI `{App:PublicBaseUrl}/api/auth/oidc/callback`, built from configuration and never from the request<br>• `prompt=create` when `prompt=create` was asked for<br><br>The callback checks the identity token's issuer, audience, signature, nonce and lifetime. It finds the user by `sub` and refuses a missing or locked-out one. It then signs in the `tevrin.auth` cookie exactly as today (14 days sliding, security stamp), reissues the XSRF token, and redirects to `returnUrl` after `ReturnUrls.Sanitize`. The correlation and nonce cookies are SameSite=Lax, HttpOnly and scoped to `/api/auth`. Any failure redirects to `/login?error=SIGN_IN_FAILED` and logs the reason, never a token | backend |
| FR-536 | **Sign out.** `POST /api/auth/logout` (antiforgery as today) clears `tevrin.auth` and returns 200 `{ endSessionUrl }`. That URL is `auth`'s `/connect/endsession` with `client_id` and `post_logout_redirect_uri={App:PublicBaseUrl}/`. The web app navigates to it. `auth` clears `tevrin.idp` without a confirmation page, because the client and URI are registered, and redirects to the marketing home page. Without a registered URI, `auth` shows Signed out. Other browsers stay signed in until their cookies expire, as today | backend + frontend |
| FR-537 | **Git-host sign-in through the IdP.** GitHub, GitLab and Bitbucket sign-in keep running in `api`. Their OAuth apps, callback URLs and secrets are unchanged, and so are the tokens they save for repository access. `api` hands the result to `auth` with a **sign-in ticket** (§4.125, D-1.0.0-74):<br>1. On `auth`'s Sign in page, a "Continue with …" button sets a binding cookie and redirects to `api`'s existing start route with `idpBinding` (the binding's hash) and `returnUrl` (the authorize URL).<br>2. `api` finishes the Git-host flow as today: it creates the account, or matches a linked one, and saves the connection.<br>3. `api` stores a ticket and redirects to `{Auth:Issuer}account/external?ticket=…`.<br>4. `auth` redeems the ticket, signs in `tevrin.idp` with `amr=ext` and `idp`, and continues the authorization request.<br><br>When a Git-host email matches an existing account that isn't linked yet, the ticket's purpose is `link`. `auth` asks for that account's password, then adds the Git-host login, marks the ticket confirmed and sends the browser to `api`'s `/api/auth/{host}/link/complete?ticket=…`. There `api` saves the pending connection it holds in its short-lived external cookie (as today) only for a confirmed ticket of the same user, and redirects to `/api/auth/signin?returnUrl=…`, which completes without a form. Linking a Git host from Account or Connections while signed in is unchanged | backend |
| FR-538 | **Retire the old sign-in.** `POST /api/auth/login` and `POST /api/auth/register` are removed (a breaking contract change, D-1.0.0-72). A Git-host start route reached without `idpBinding` either links the host to a signed-in session, as today, or redirects to `/api/auth/signin`. `GET /api/auth/providers` stays for the Account and Connections pages. The web app's `/login` and `/register` become redirect pages: `/login?returnUrl=X` goes to `/api/auth/signin?returnUrl=X`, and `/register` goes to the same with `prompt=create`. `/login?error=SIGN_IN_FAILED` shows its message and a **Try again** button instead of redirecting. The 401 handler and AppGuard still go through `/login`, so when the `auth` session is still alive, an ended session signs in again with no form. The marketing site's Sign in and Get started link to `/login` and `/register`. Personal access tokens are unchanged | backend + frontend |
| FR-539 | **Tests for sign-in.** Integration tests run the `api` and `auth` factories on one database and drive the browser flow with clients that keep cookies. They cover:<br>• registration, sign-in and sign-out<br>• a returning session with no form, and `prompt=create`<br>• a wrong password, and lockout<br>• a tampered `state`, a reused code, a wrong `redirect_uri`, and a missing PKCE verifier<br>• a developer app trying the code flow<br>• the first account becoming Admin<br>• every row of §4.125, against the fake Git hosts<br><br>Other integration tests sign in through a test-only seam, `POST /api/testing/sign-in`. It is mapped only when the environment is `Testing` or the E2E mode is on, and `api` fails to start if it would be mapped anywhere else (D-1.0.0-76). `ApiSession` and the E2E support helpers use it. The E2E job starts `auth`. One Playwright spec registers, signs in and signs out through the `auth` pages, and runs axe on `/account/signin` and `/account/register` | backend + frontend + CI |
| FR-540 | **Run and deploy.** Every environment runs `auth`, because the web app can't sign in without it:<br>• the dev loop: `dotnet run --project backend/src/Tevrin.Auth` on port 5081, added to CLAUDE.md's commands<br>• Kubernetes: issuer `http://localhost:8081/`, redirect URI `http://localhost:8080/api/auth/oidc/callback`<br>• Railway<br><br>New variables:<br>• on `api` and `auth`: `Auth__WebClient__ClientSecret`, generated once per environment in `.railway/railway.ts` and shared by reference, or set in `secrets.env` for Kubernetes<br>• on `auth`: `Auth__WebClient__RedirectUris__0` and `Auth__WebClient__PostLogoutRedirectUris__0`<br>• on `api`: `Auth__Issuer` and `Auth__MetadataAddress`<br><br>`deploy.yml` refuses to deploy an environment whose `AUTH_ENABLED` isn't `true`. `smoke-remote.sh` signs in through the `auth` pages with curl and a cookie jar, registering its smoke account there if needed, before its signed-in checks; `scripts/perf` use the same helper. The `auth` pages' CSP is `default-src 'none'; style-src 'self'; img-src 'self'; font-src 'self'; form-action 'self' <web origin>; frame-ancestors 'none'; base-uri 'none'` | deploy + CI |

**FR-530–FR-540 acceptance**
- Given discovery on `auth`, then it lists `authorization_endpoint`, `end_session_endpoint`, `code` in `response_types_supported`, `authorization_code` and `client_credentials` in `grant_types_supported`, and `S256` as the only code challenge method (FR-530).
- Given a signed-out browser on `/home`, when the user signs in on `auth`, then they land on `/home` with a `tevrin.auth` cookie, `GET /api/auth/me` returns them, and no page on the web domain ever received their password (FR-532, FR-535).
- Given a browser whose `tevrin.auth` cookie has expired while `tevrin.idp` is still valid, when it opens `/build`, then it is signed in again with no form (FR-535, FR-538).
- Given `/register` on a new database, when the first user creates an account, then they are Admin, and the second account is User (FR-533).
- Given each rejected authorize request in §4.123 (unknown `redirect_uri`, no or `plain` code challenge, a developer app's client id), then the listed error, and no code is issued (FR-530, FR-531).
- Given a code redeemed once, when it is redeemed again, then `invalid_grant` (FR-530).
- Given sign-out, then `tevrin.auth` and `tevrin.idp` are both cleared, the browser ends on `/`, and opening `/home` shows the sign-in form (FR-536).
- Given GitHub sign-in on preview, when a new user continues with GitHub, then they are signed in, their GitHub connection is saved as before, and the identity token's `idp` is `github` (FR-537).
- Given each row of §4.125, then redemption gives the listed result (FR-537).
- Given `POST /api/auth/login`, then 404, and `api.json` no longer lists it (FR-538).
- Given `ASPNETCORE_ENVIRONMENT=Production` with the testing seam turned on, then `api` exits non-zero; given Production with no web client secret, then `auth` exits non-zero (FR-531, FR-539).
- Given a deploy where `AUTH_ENABLED` isn't `true`, then `deploy.yml` stops before deploying `web` (FR-540).
- Given an `auth` restart, then an open `tevrin.idp` session stays valid, because its key ring is in the database (FR-534).

### 3.12 Marketing site (PR 9: M112)

Added 2026-12-10 (D-1.0.0-79). Amended 2026-12-13 from Ben's design research (D-1.0.0-92 to D-1.0.0-95, D-1.0.0-97): FR-542, FR-545 and FR-546 are rewritten in place, and FR-559 to FR-563 are added. Agents building it load the `ai-product-marketing-site` skill (D-1.0.0-96). The site presents Tevrin as two parts: **Tevrin Engine** and **Tevrin Build**.
- **Tevrin Engine** covers engine projects, the workflow builder, rules, runs, the official packs, the marketplace and developer apps.
- **Tevrin Build** covers build projects: the governed software lifecycle.

It leads with Tevrin Engine, and every part of Tevrin has at least one section (§7.1). This amends 0.6.0 FR-210 to FR-218.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-541 | **Names.** Marketing copy, page metadata and the changelog's 1.0.0 entry use "Tevrin Engine" and "Tevrin Build". In the app, the lists stay "Engine projects" and "Build projects". "SDLC" appears only as a description ("Tevrin Build runs the software development lifecycle") | frontend |
| FR-542 | **Home page**, nine sections in order, each answering one visitor question (D-1.0.0-94). Section ids in brackets:<br>1. **Hero** (`hero`): the §7.1 headline and subhead ending "Free while in preview."; **Get started** (→ `/register`) and **Run a sample** (→ `/demo`), and a "Read the docs ↗" text link; the animated sample run of FR-559; a **Works with** strip under it (LLM providers, Git hosts, trackers, deploy platforms, market data, as text marks).<br>2. **Proof** (`proof`): FR-560.<br>3. **Design, add rules, run** (`workflow`): one tabbed section (a small tabs component following the WAI-ARIA tabs pattern, keyboard operable; not Radix, because the 0.6.0 S8 bundle test keeps `radix-ui` off `/`, D-1.0.0-99), one dark product preview per tab. **Design:** the canvas, agents, artefact templates, HTTP tools, communication flows. **Rules:** checks, computations, data sources, formulas. **Run:** the run graph, live status, the timeline, gates, artefacts, replay, schedules and webhooks.<br>4. **Official packs** (`packs`): five use-case cards. Each states the job as an outcome ("Turn a job ad into a tailored application"), names its agents as roles, names the gate where a person decides, and links to `/product/packs#<pack>`.<br>5. **Governed by design** (`control`): gates and approval modes (strict, advisory, autonomous), versioned artefacts, rollback, audit, isolation, HTTP tool approvals. Control is the pitch, not a footnote.<br>6. **Share and integrate** (`developers`): the marketplace (public, and private with invites) and developer apps (OAuth, the consumer API, webhooks), with a token request and a run start side by side and FR-563's **Copy setup prompt**.<br>7. **Tevrin Build** (`build`): the six phases as a strip with gates as gaps, Git hosts, issue trackers and deployments; links to `/product/build`.<br>8. **Latest changes** (`changes`): the newest three to five changelog entries.<br>9. **Questions and closing CTA** (`closing`): the first five FAQ questions (including "Is it free?"), then "Build your first workflow" with the hero buttons and "Free while in preview."<br><br>The self-host block goes. Previews are static components with fixture data (FR-220), drawn in the dark product theme in both site themes. The canvas and run previews don't load `@xyflow/react`, so the `/` first-load budget holds. Every feature the dropped sections covered stays on a product page (§7.1 coverage) | frontend |
| FR-543 | **Product pages.** `/product` becomes an overview of the two parts, with a card per area. New pages: `/product/engine`, `/product/packs`, `/product/marketplace`, `/product/developers` and `/product/build`. Each has one `h1`, an anchored section per feature of §7.1's coverage table, a docs link per section, and the Get started CTA. Every feature in that table is on at least one page | frontend |
| FR-544 | **How it works.** Two walk-throughs with anchors. `#engine`: create an engine project, build the pack on the canvas, add rules, run it and decide gates, publish it, and call it from an app. `#build`: idea to release, as today | frontend |
| FR-545 | **No repository links or self-hosting on the marketing site.**<br>• **Removed:** the `/self-host` page (`/self-host` redirects with 308 to `/`), with `self-host.ts`, `self-host-commands.ts` and their tests. The header, footer, home page and every other marketing page have no link to the GitHub repository and no self-hosting copy: no install commands, requirements, "run it on your own infrastructure" or install paths.<br>• **Kept:** GitHub as a Git-host integration, and links to the docs in the header, footer, hero and every product section.<br>• **Pricing:** `/pricing` (FR-562) is the page for "what does it cost".<br>• **FAQ:** "Is it free?" answers "Yes. Tevrin is free to use while it's in preview. There's no billing.", with no licence or repository link. "How do I self-host it?" goes, and "Still have questions?" links to the docs only.<br>• **"Free while in preview"** shows in the hero, the closing CTA and the FAQ.<br>• **Test:** a content test fails if a marketing route renders a link to `github.com/BenFielder1`, or the words "self-host", "self-hosting" or "open source". | frontend |
| FR-546 | **Navigation and metadata.**<br>• **Header:** the logo (small mark, FR-552), **Engine** (`/product/engine`), **Build** (`/product/build`), **Marketplace** (`/product/marketplace`), **Developers** (`/product/developers`), **Pricing** (`/pricing`), Docs ↗; on the right, Sign in and Get started. Nav labels use the FR-555 label style.<br>• **Footer columns:**<br>&nbsp;&nbsp;– Tevrin Engine: Overview, Workflow builder, Rules, Runs, Official packs, Sample run<br>&nbsp;&nbsp;– Share and integrate: Marketplace, Developer apps, Consumer API reference ↗, OAuth reference ↗<br>&nbsp;&nbsp;– Tevrin Build: Overview, How it works, Integrations<br>&nbsp;&nbsp;– Resources: Docs ↗, How it works, Changelog, Pricing, Security, FAQ<br>• **Metadata:** titles, descriptions, Open Graph text, the sitemap and `marketingPaths` follow, including `/pricing` and `/demo`. `og.png` is regenerated with the new mark and tagline (FR-551) | frontend |
| FR-559 | **Hero run.** The hero preview is the job-application pack (D-1.0.0-97) as a static graph with its real stage titles: Scout the posting → Assess the fit → Score the fit → Tailor the CV → Write the cover letter → Render the application → **Review and send it yourself** (the gate) → Track the application. Agents are named as roles.<br>• **Animation, CSS only:** stages light in order using the FR-553 segment states. The run then stops at the gate, where an **Approve** button and the words "Waiting for you" show, holds for about 3 s, approves, and finishes. One loop is 10 to 14 s. It starts only after the `h1` has painted, and it pauses when the hero leaves the viewport or the tab is hidden.<br>• **Reduced motion:** a static frame with the run waiting at the gate, so the human decision is still visible.<br>• **Labels:** the preview has an accessible name ("A sample job-application run, waiting for your approval"), and it isn't a link or a control | frontend |
| FR-560 | **Proof strip.** No customer logos, quotes or invented numbers (D-1.0.0-94). It shows only facts computed from committed content:<br>• "5 official packs", from the packs content<br>• "<n> releases since <first release month and year>", from `changelog.ts`<br>• "<n> LLM providers", from the integrations content<br>• "A sample run you can play without an account" (→ `/demo`)<br>• "Free while in preview"<br>`content-truthfulness.test.ts` checks that each number equals its source | frontend |
| FR-561 | **Sample run** at `/demo`, with no account and no API call (D-1.0.0-92).<br>• **What it plays:** a recorded-style replay of one job-application run. The data is a committed fixture (`features/marketing/content/demo-run.ts`) with example data. A unit test validates every artefact in it against the careers pack's JSON schemas in `backend/src/Tevrin.Pack.Careers/Schemas/`.<br>• **The page:** the static run graph (no `@xyflow/react`), the run header with the FR-553 indicator, the timeline, and the artefacts, opened as the app shows them (JSON views and the rendered Markdown application pack).<br>• **Controls:** **Play** / **Pause** and **Next step**.<br>• **At the gate the replay stops.** The visitor sees the gate card (FR-567's layout, what each choice does), then chooses **Approve**, which finishes the run, or **Reject**, which shows what the definition does on reject and offers Approve again.<br>• **The end:** "That's a Tevrin run. Build your own" with Get started, and Read the docs.<br>• **Labelling:** "A sample run with example data. No account needed." shows at the top. No text claims it ran live.<br>• **Reduced motion:** steps change without animation.<br>• **Budget:** `/demo` has its own first-load budget of 250 KB gzipped, checked by `check-js-budget.mjs` | frontend |
| FR-562 | **Pricing** at `/pricing` (D-1.0.0-95). The heading is "Free while in preview".<br>• **Included:** every feature on the product pages.<br>• **What you bring:** an LLM provider key. LLM calls are billed by your provider, not by Tevrin. App runs use the app owner's key. To see a run before you add a key, play the sample run (`/demo`). The hosted service has no Fake provider (FR-157), so no page offers it as a way to try Tevrin (D-1.0.0-98).<br>• **The limits that exist today,** quoted from §4.113 and §4.103 with their real values (rate limits, quotas, pack and upload limits). It invents none.<br>• **After preview:** "When preview ends, we'll publish pricing at least 30 days before anything changes." (Q17).<br>• **The FAQ's "Is it free?"** links here.<br>The page has no billing, prices or plans | frontend |
| FR-563 | **Copy setup prompt.** A button in the `developers` section and on `/product/developers` copies a plain-text prompt for a coding agent: what Tevrin's consumer API is, the docs URLs of the integration guide, the OAuth reference and the consumer API reference, and the steps (register an app, request access, get a token, start a run, decide a gate, read an artefact). The text holds no secret, no repository link and no self-hosting copy. The button gives copy feedback through a polite live region | frontend |
| FR-547 | **Security, Integrations and FAQ content.**<br>• **Security** adds: sign-in through Tevrin's own identity provider, client credentials for apps, per-workflow scopes, isolation between consumers and publishers, HTTP tool address rules and approvals, and encrypted consumer secrets.<br>• **Integrations** adds market data (Polymarket, Alpaca) and the consumer API, and no longer presents Docker or Kubernetes as install targets.<br>• **FAQ** adds: What's the difference between Tevrin Engine and Tevrin Build? Can my own app run a workflow? Can I keep a workflow private? Do I need a repository? Which LLM providers work? Who pays for an app's LLM calls?<br>• **Truthfulness:** every claim maps to a shipped 1.0.0 feature (`content-truthfulness.test.ts`). | frontend |

**FR-541–FR-547, FR-559–FR-563 acceptance**
- Given `/`, then the `h1` is the §7.1 headline, the section ids are FR-542's nine in order, the hero has Get started and Run a sample and a docs link, and "Free while in preview" appears in the hero and the closing section (FR-542, FR-545).
- Given each §7.1 coverage row, then its page has the anchored section with a docs link (FR-543).
- Given every marketing route, then no link points at `github.com/BenFielder1`, and no text says "self-host", "self-hosting" or "open source"; given `/self-host`, then 308 to `/` (FR-545).
- Given the header at 375 px and 1440 px, then Sign in and Get started are visible without scrolling, and the links are FR-546's, in order (FR-546).
- Given the sitemap, then it lists the five new product pages, `/pricing` and `/demo`, and not `/self-host` (FR-546).
- Given the FAQ, then "Is it free?" says it is free while in preview and links only to `/pricing` and the docs (FR-545, FR-547, FR-562).
- Given `prefers-reduced-motion: reduce`, when `/` loads, then the hero shows the run waiting at "Review and send it yourself" and nothing animates (FR-559).
- Given the proof strip, then each number equals its computed source, and no customer logo or quote renders (FR-560).
- Given `/demo` and no session, when the visitor presses Play and then Approve at the gate, then the run reaches its end and the closing CTA shows, and the replay makes no request to `/api`; only the marketing shell's usual session check runs (FR-561, D-1.0.0-99).
- Given `demo-run.ts`, then every artefact in it validates against its careers schema (FR-561).
- Given `/pricing`, then every limit it quotes equals the value in §4.103 or §4.113, and it shows no price or plan (FR-562).
- Given a click on Copy setup prompt, then the clipboard holds the prompt, the live region says "Copied", and the text has no `github.com` link (FR-563).

### 3.13 Docs (PR 9: M113)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-548 | **Official pack guides get their own section.** The five guides move from `docs/guides/` to `docs/packs/`, titled "Official packs" and placed in the nav after Guides (D-1.0.0-80):<br>• `impulse-coaching.md`, `job-applications.md`, `content-studio.md`, `forecasting-desk.md` and `market-research-desk.md`<br>• an index page that says what an official pack is and both ways to use one: create an engine project from it, or call it from an app<br><br>Each guide has `redirect_from` for its old `/guides/<old-name>/` URL; `jekyll-redirect-from` is already on. Every link in the docs, the app and the marketing site points at the new URL, and `check-docs-links.rb` requires the five redirect pages | docs + CI |
| FR-549 | **Docs brought up to date for 1.0.0.**<br>• **`index.md`:** introduces Tevrin Engine and Tevrin Build, with "Where to start" for each, and points "Source of truth" at the root `SPEC.md` while 1.0.0 is built.<br>• **Getting started:** `first-project.md` covers a first engine project, both from an official pack and blank on the canvas, and a first build project. The prerequisites and dev-loop pages start `auth` too.<br>• **`guides/index.md`:** groups the guides as Tevrin Engine (build a pack, rules and formulas, triggers and webhooks, publish and share, integrate a workflow, pipelines and packs), Tevrin Build (connections, Git hosts, issue trackers, stacks, deployments) and shared (LLM providers, notifications). The duplicate `nav_order: 18` is fixed.<br>• **Every current page:** says "build project" and `/build/` URLs, and covers Markdown run inputs.<br>• **Reference:**<br>&nbsp;&nbsp;– `configuration.md`: every 1.0.0 variable, including the web client's<br>&nbsp;&nbsp;– `architecture.md`: the §4.123 sign-in sequence<br>&nbsp;&nbsp;– `api-and-contract.md`: three hosts and their contracts<br>&nbsp;&nbsp;– `testing.md`: `auth` in E2E and the sign-in seam<br>&nbsp;&nbsp;– `oauth.md`: the code flow for `tevrin-web` only, the new endpoints and identity token claims<br>• **Operations:**<br>&nbsp;&nbsp;– `auth-host.md`: the web client and its secret rotation, the key ring, the sign-in pages and Git-host tickets<br>&nbsp;&nbsp;– `upgrading-to-1.0.0.md`: everyone signs in once more, `/projects` moves to `/build`, `auth` must be live before the deploy, and the new variables<br>&nbsp;&nbsp;– `railway.md`, `local-kubernetes.md` and `ci.md`: `auth` is required | docs |
| FR-550 | **Docs freshness check.** `scripts/ci/check-docs-terms.mjs` runs in `docs.yml` and fails when a current page uses a retired term: "SDLC project", "Pipeline tab", `/api/auth/login`, `/api/auth/register`, an app URL under `/projects/`, or a link to a moved pack guide. Current pages are everything except the frozen `0.x` folders, `docs/1.0.0/` (the design research and brand files), `history/` and the upgrading pages. An allowlist of lines in `scripts/ci/docs-terms-allow.txt` covers deliberate mentions | docs + CI |

**FR-548–FR-550 acceptance**
- Given `/guides/forecasting-desk-pack/`, then it redirects to `/packs/forecasting-desk/`, and html-proofer passes (FR-548).
- Given a docs page that says "SDLC project" outside the allowlist, then `docs.yml` fails (FR-550).
- Given `getting-started/first-project.md`, then following it on a fresh dev loop reaches a completed Fake-provider run in an engine project and a build project's first gate (FR-549).
- Given `docs/reference/oauth.md`, then it documents `/connect/authorize`, `/connect/endsession`, the identity token claims, and that only `tevrin-web` uses the code flow (FR-549).

### 3.14 Brand system (PR 9: M111)

Added 2026-12-13 from Ben's design research (D-1.0.0-90, D-1.0.0-91). Tevrin **evolves** its mark rather than replacing it: the segmented hexagon with a solid T stays, and is re-told as "segments are stages, gaps are gates". Six is the shape, not a count of phases. Agents load the `ai-brand-direction` skill (D-1.0.0-96). `frontend/src/components/brand-geometry.ts` and `src/lib/ui/tokens.ts` stay the single sources, and `npm run brand:assets` writes every file. Tokens and type are in §7.3.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-551 | **One-colour mark with a signal segment** (option B in `docs/1.0.0/logo-options.png`).<br>• **Colours:** the T and five segments use the ink colour (light `#0F172A`-family foreground on light, near-white on dark, the §7.3 values). One segment, the top-right one, is the indigo **signal** (the §7.3 `--signal`). The gradient is retired from the mark, the lockup, the favicon, the tile icons and `og.png`, and so are the tokens `--brand-from` and `--brand-to`.<br>• **Mono variants:** the T and all six segments are ink, for print and badges.<br>• **The files:** `brand-assets.ts` writes the sources to `docs/1.0.0/brand/`, because `docs/0.6.0/brand/` is frozen and keeps the old files as history, and the served copies to `public/`. `og.png` uses the new mark and the §7.1 headline.<br>• **The wordmark** "Tevrin" is kept | frontend + docs |
| FR-552 | **Small-size mark.** A variant for 16 to 24 px with thicker segments and wider gaps, so the gaps stay open. `brand-geometry.ts` exports it, and the favicon, `icon-32.png`, the marketing header, the app sidebar and the `auth` pages use it at those sizes.<br>A unit test renders it at 16 px and checks each gap is at least 1.5 px and each segment at least 2 px wide. A second test checks the full mark is never drawn below 32 px | frontend |
| FR-553 | **The segments as Tevrin's live indicator** (option C, the signature move; §4.126).<br>• **`SegmentIndicator`** in `components/brand/` is a pure function of a state that draws the mark with each segment done, current, failed or pending. It has an accessible name ("Run 3 of 8 stages done, waiting for you").<br>• **A loader:** an indeterminate mode, one signal segment stepping clockwise, replaces the page-level spinners in the app and on `/demo`. Skeletons stay for content.<br>• **Run-state icons:** five static SVGs in `public/brand/` (`favicon-running.svg`, `favicon-waiting.svg`, `favicon-failed.svg`, `favicon-done.svg` and the default). Engine run pages switch the tab's icon to match the run, and restore the default when the user leaves. Static files keep the CSP's `img-src` unchanged.<br>• **Reduced motion:** nothing moves; the states stay distinct through segment fill and the text label | frontend |
| FR-554 | **Colour roles** (§7.3).<br>• **Chrome is monochrome:** warm neutral surfaces, ink text, and borders rather than shadows.<br>• **Indigo is the one signal:** primary actions, "active" and "Waiting for you".<br>• **Status keeps its semantic tones:** success emerald, warning amber, destructive rose. Cyan is retired as an accent and focus colour; focus rings use `--ring` (indigo, at least 3:1 against both surfaces).<br>• **Tests:** `tokens.test.ts` checks every text pair for WCAG AA in both themes, and every non-text pair (focus ring, borders of inputs, status dots) for 3:1. It also checks that `--signal` and `--warning` differ in hue by at least 60°, so the signal never reads as a status | frontend |
| FR-555 | **Type treatment** (Geist only, no display face; D-1.0.0-91).<br>• **Display sizes** (`text-4xl` and up): weight 500 and tracking −0.02em.<br>• **Two-tone headings:** a `Heading` component renders an optional second line in `muted-foreground` (as Kuga does). It is used on every marketing `h1` and section `h2`, and on the `auth` pages' `h1`.<br>• **Labels:** eyebrows, section labels, table column headers, status chips in run views and the marketing nav use Geist Mono, uppercase, at `text-xs` with +0.04em tracking. Body and buttons in the app stay Geist Sans.<br>• **A test** checks that no page outside `/` and the product pages loads a font other than the two Geist families | frontend |
| FR-556 | **Motion and the gate motif.** One signature, the gate as a gap in a line, used in four places:<br>1. the hero run (FR-559)<br>2. loaders (FR-553)<br>3. the run graph, where an edge into a gated stage is drawn with a visible gap and the gate's state<br>4. empty states (FR-573), drawn as the mark with all segments pending<br><br>**Timing:** UI transitions keep the 150 to 250 ms tokens. Only explanatory sequences (the hero, `/demo`) run longer.<br>**Reduced motion:** every animation, including Tailwind `animate-*` and CSS keyframes, has a fallback. A test fails if a stylesheet declares an animation outside a `prefers-reduced-motion: no-preference` block or the motion-safe variant | frontend |
| FR-557 | **The `auth` pages match** (D-1.0.0-91).<br>• **Look:** `auth.css` is generated from `tokens.ts` by `brand-assets.ts`, not hand-edited, with the same surfaces, ink, signal, radius and type as the marketing site. The pages use the small mark and FR-555's two-tone `h1` and labels.<br>• **Theme:** they follow `prefers-color-scheme`, because `auth` is another origin and can't read the web app's saved theme.<br>• **Test:** a unit test fails if `auth.css` differs from what the generator writes.<br>§7.2's copy, CSP and accessibility rules are unchanged | frontend + backend |
| FR-558 | **Brand page and docs site.**<br>• **`docs/brand.md`** tells the new meaning (segments are stages, gaps are gates), shows the variants from `docs/1.0.0/brand/`, and gives clear space, minimum sizes (full mark 32 px, small mark 16 px), the signal-segment rule, the live-indicator states, and the don'ts: no gradient, no recolouring the signal, no rotating the mark.<br>• **The docs site** logo and favicon point at the new files | docs |

**FR-551–FR-558 acceptance**
- Given `npm run brand:assets`, then `docs/1.0.0/brand/` and `public/` hold the new files, no generated SVG contains a `linearGradient`, and `docs/0.6.0/brand/` is unchanged (FR-551).
- Given the small mark rendered at 16 px, then every gap is at least 1.5 px (FR-552).
- Given each worked example of §4.126, then `SegmentIndicator` draws exactly those segment states (FR-553).
- Given a run page for a run waiting on a gate the viewer can decide, then the tab's icon is `favicon-waiting.svg`; after leaving the page, it is the default icon (FR-553).
- Given the token pairs, then every text pair passes AA and every non-text pair 3:1 in both themes, and no token named `brand-from`, `brand-to` or a cyan accent remains (FR-554).
- Given `auth.css` and the generator's output, then they are identical (FR-557).
- Given `prefers-reduced-motion: reduce`, then no element on `/`, `/demo`, a run page or the `auth` pages has a running animation (FR-556).

### 3.15 App UI (PR 10: M114–M116)

Added 2026-12-13 from Ben's design research (D-1.0.0-88, D-1.0.0-89). The app moves to the §3.14 system and becomes a control surface for agents, built only from data the API already returns. **PR 10 doesn't change `backend/openapi/api.json`.** When a pattern needs data the API doesn't give, it shows what is there, and the gap is logged in PROGRESS.md for 1.1.0. Agents load the `agent-app-ui` skill (D-1.0.0-96). A complete visual overhaul is allowed, but FR-574 holds.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-564 | **Shell and density.**<br>• **The shell:** the sidebar and header (`nav-config.ts` still the single source) use the small mark, the warm surfaces and the FR-555 labels.<br>• **Less chrome:** cards have 16 px padding, a 1 px border and no shadow.<br>• **Tables for lists:** projects (both kinds), runs, apps, app runs, versions, invites and grants are tables at 768 px and wider, and stacked rows below. Marketplace listings stay cards.<br>• **PageHeader** keeps the title, description and actions on every page (FR-208).<br>• **Dark theme** is first-class: every page is checked in both themes by the Playwright axe pass | frontend |
| FR-565 | **One status vocabulary** (§4.127) across the run graph, stage table, timeline, run lists, the gate inbox, Home, notifications and badges, in one module (`src/lib/status.ts`). `engine/labels.ts` and `LIFECYCLE_STATUS_STYLES` read from it.<br>• **"Waiting for you"** is the only filled badge: the signal colour, a hand icon and the label. It shows only when the viewer can act (decide the gate, or supply the input); otherwise the state reads "Waiting for approval" or "Waiting for input" in the neutral style.<br>• **Colour is never the only signal:** every status has a dot or icon and a label | frontend |
| FR-566 | **Home leads with what needs you.**<br>• **First section,** "Waiting for you": gates and inputs across every project and app the viewer can act on, oldest first, at most five, each with its project, run, stage and waiting time, and a link to `/gates`. With none, it says "Nothing needs you right now" and shows the latest runs.<br>• **The Gates nav item** shows the count of items waiting for the viewer (hidden at 0, "99+" above 99), and its accessible name includes the count.<br>• **The landing page** stays `/home` (FR-207) | frontend |
| FR-567 | **Gate cards** on the run page, the gate inbox, Home and Build project gates. Each card shows:<br>• what is being decided: the gate's title and the artefact and version it decides on, with a link to open it<br>• what each choice does, from the definition graph (FR-449): Approve names the stage or stages that start next, and Reject names where the run goes (a rework stage, or "The run ends as rejected"). For Build projects, it uses the lifecycle's rules<br>• the Why panel (FR-568), collapsed<br>• the actions the gate kind already has, each irreversible one behind a confirmation<br>• once decided, who decided, when, and the comment<br><br>The words come from one helper with a unit test per gate kind | frontend |
| FR-568 | **Why panel** on every gate card and artefact view. In this order, showing only the rows the API returns:<br>1. **Made by:** agent role, model and provider, and prompt version<br>2. **Inputs used:** run inputs and upstream artefacts with their versions, as links<br>3. **Checks:** rules, guards and checks that ran, each passed or failed, with its findings<br>4. **Retries:** attempts and why<br>5. **Assumptions:** only when the artefact marks them<br><br>It never shows raw model reasoning or prompts the viewer may not see (a consumer's view keeps §4.111's rules). It is a disclosure (button + region) that keyboards can reach | frontend |
| FR-569 | **Agent role cards** on the pack builder's Agents page, the canvas inspector and the run page.<br>• **Each card shows:** the role name and purpose, the model and provider, tools as chips with their tier (read, write, destructive, with an icon and a label), the artefacts it reads and writes, and its handoffs (communication flows).<br>• **On a run page,** the agent of the active stage is marked "Working", and an agent whose stage waits at a gate is marked "Waiting for you" or "Waiting for approval" | frontend |
| FR-570 | **Activity timeline beside the graph.** On the run page, the timeline sits to the right of the run graph at 1280 px and wider, and below it on narrower screens.<br>• **The current step** is pinned at the top.<br>• **Filters:** by entry kind (stage, agent run, gate, artefact version, failure) and by stage. Choosing a graph node filters to its stage, and **Clear** removes the filter.<br>• **Verbosity:** **Summary** shows stage entries, gates, artefact versions and failures; **Detailed** shows everything. The choice is remembered per user in localStorage.<br>• **Live entries** stream in without moving what the user is reading. A polite live region announces gates raised and failures | frontend |
| FR-571 | **Failure states say three things.** Run failures, stage errors (FR-408), tool-call failures, gate errors and page-level load errors use one `FailureCallout`:<br>1. **What happened:** a plain sentence, from the errorCode copy in `src/lib/errors`<br>2. **What Tevrin did,** only what is true from the data: for example "Tried 3 times, then stopped the run at Tailor the CV", or "Nothing was changed"<br>3. **What you can do:** the actions that exist (retry the stage, start a new run with the same inputs, open the artefact, edit the tool, read the docs link)<br><br>A bare error code is never shown alone. Each errorCode in the copy table has a "what you can do" line, and a unit test checks every code has one | frontend |
| FR-572 | **Receipts.** In the run timeline and the Build project activity, every artefact-version entry links to that version and to its diff with the previous version. In a Build project, where rollback is allowed, it also offers the rollback action, with its existing confirmation. Each gate decision links to its gate card | frontend |
| FR-573 | **Empty states start from something real.** Each empty state has the pending mark (FR-556), one sentence and real actions:<br>• Engine projects: **Start from an official pack** (opens `/engine/new` with the pack choice open) and **Start blank**<br>• Runs: **Start run** (the app's existing label, D-1.0.0-101)<br>• Apps: **Register an app** and the integration guide<br>• Gates: "Nothing needs you right now"<br>• Marketplace with filters: **Clear filters**<br>• Build projects: **Import a repository** and **New build project** | frontend |
| FR-574 | **Every feature stays** (D-1.0.0-89).<br>• **Routes:** `scripts/ci/app-routes.txt` is committed at the start of M114 with every page under `src/app/(app)`. A Vitest test fails if any of them is missing, or a new one isn't listed.<br>• **Tests:** every existing unit and E2E test passes. A test changes only its selectors or copy, and each change cites FR-564 to FR-573.<br>• **Behaviour:** no endpoint call, permission check or form field is removed, and the `api.json` contract and the generated client are unchanged | frontend + CI |
| FR-575 | **Run header.** Every engine run page and app run page has a header showing:<br>• the run's status (§4.127) and the `SegmentIndicator` (§4.126)<br>• the current stage<br>• the approval mode where the run has one (strict, advisory, autonomous) as a read-only three-position display with the current one marked and labelled<br>• elapsed time, tokens and cost, where recorded<br>• the run controls that exist today, where the cancel confirmation says what happens to work in progress, worded from what the engine does<br><br>The header stays visible while the page scrolls | frontend |

**FR-564–FR-575 acceptance**
- Given each §4.127 row, then the status helper returns that word and style (FR-565).
- Given a run waiting on a gate, when a Viewer opens it, then it reads "Waiting for approval"; when an Editor who can decide opens it, then it reads "Waiting for you" with the filled style, and Home and the Gates count include it (FR-565, FR-566).
- Given a gate whose approve edge leads to "Track the application", then its card says Approve starts "Track the application" (FR-567).
- Given an artefact with a failed check, then its Why panel lists the check as failed with its finding (FR-568).
- Given a run page, when the user selects the "Tailor the CV" node, then the timeline shows only that stage's entries until **Clear** (FR-570).
- Given a stage that failed after three attempts, then the callout states the failure, "Tried 3 times", and offers the actions the run allows (FR-571).
- Given `app-routes.txt`, then every listed page exists, and the E2E suite passes with no test deleted (FR-574).
- Given the PR 10 diff, then `backend/openapi/api.json` and `frontend/src/api/generated/` are unchanged (FR-574).
- Given each restyled page in both themes, then axe reports no serious or critical issue (FR-564).

## 4. Domain rules

### 4.101 Project kinds

| | `sdlc` | `engine` | `app` |
| --- | --- | --- | --- |
| Created by | the new-project wizard | `POST /api/engine-projects` | the consumer API, on first use of a subject (§4.112) |
| Repository, idea, stack, deployments, releases | yes | no | no |
| SDLC run and lifecycle columns | yes | none (columns keep neutral defaults, such as an empty idea; no SDLC run) | none |
| Pack | none (the SDLC pipeline) | exactly one: its own user pack, or one official pack | one published pack, of any publisher |
| Listed in | `/projects` | `/engine` | nowhere (reached through `/apps/{id}/runs`) |
| Members | as today | as today | the app's owner, as Owner; not editable |
| Deleted by | Owner | Owner (refused with 409 `CONFLICT` while its pack has a `listed` or `unlisted` listing: withdraw first) | deleting the app, or the workspace |

A project's kind never changes. `PROJECT_KIND_MISMATCH` examples: `impulse-coach` on an `sdlc` project; `sdlc` on an `engine` project; `job-application` on an engine project bound to `coach`.

### 4.102 Moving existing non-SDLC runs (FR-444)

For each `sdlc` project **P** and each official pack **K** for which P has at least one run, schedule, webhook, project-scope artefact or feedback entry of K's pipelines:
1. Create an engine project named `"<P's name> · <K's title>"`, bound to K, with P's members and roles, P's LLM settings and notification settings, and `created_at` = now.
2. Re-point to it, by `project_id`: K's pipeline runs and their stage executions, artefacts, gates, agent runs, outcome scores, jobs; K's schedules, webhooks and deliveries; K's agent feedback; and audit events that reference those runs. Ids don't change.
3. Record `(P, K, new project)` in `engine_project_moves`.

The move runs in one transaction per (P, K). It is idempotent: a pair already in `engine_project_moves` is skipped. P's SDLC data is untouched. Paused or active runs keep their state, and their queued jobs carry the new `project_id`.

**Example.** Project "Impulse" (members: Ana Owner, Raj Viewer) has the SDLC run, 4 `impulse-coach` runs with one webhook, and 2 `job-application` runs. After the move: "Impulse" has only its SDLC run; "Impulse · Impulse coaching" (engine, `coach`) has 4 runs and the webhook; "Impulse · Job applications" (engine, `careers`) has 2 runs; Ana is Owner and Raj Viewer of both; `engine_project_moves` has 2 rows. Running the job again changes nothing.

### 4.103 Keys, slugs and limits

- **Component key** (agent, template, tool, flow, pipeline): `^[a-z][a-z0-9_]{1,39}$` for artefact templates (they are artefact keys), `^[a-z][a-z0-9-]{1,39}$` for the others. Unique per kind within a pack. A key in use by a pipeline can't be deleted (409 `CONFLICT`, naming the users).
- **Pack slug**: `^[a-z][a-z0-9-]{2,39}$`, no `--`, not ending in `-`, unique across all packs (case-insensitive), not reserved. Reserved: `sdlc`, `coach`, `careers`, `studio`, `forecasting`, `markets`, `tevrin`, `engine`, `official`, `admin`, `api`, `auth`, `new`. `PACK_SLUG_TAKEN` (409) when taken or reserved.
- **Limits per pack**: 30 agents, 50 artefact templates, 20 tools, 60 rules (each ≤ 20 checks, ≤ 20 examples, and examples ≤ 256 KB in all), 20 secrets, 20 flows, 5 pipelines, 60 nodes per pipeline. A prompt ≤ 60,000 characters; a schema ≤ 100 KB; a canvas document ≤ 500 KB. Over a limit: 409 `LIMIT_EXCEEDED`, naming the limit.
- **Import**: a zip ≤ 5 MB with ≤ 200 entries, each ≤ 2 MB uncompressed and 20 MB in total; only the FR-462 paths and extensions; UTF-8 text only; no absolute paths, `..` segments or symlinks; YAML read with the engine's `SafeYamlReader`. Any failure gives 400 `IMPORT_INVALID` with every problem listed, and nothing is changed.

| Slug | Result |
| --- | --- |
| `acme-triage` | accepted |
| `Acme` | 400 `VALIDATION` (uppercase) |
| `ab` | 400 `VALIDATION` (too short) |
| `coach` | 409 `PACK_SLUG_TAKEN` (reserved) |
| `acme--triage`, `acme-` | 400 `VALIDATION` |

### 4.104 Snapshots and versions

A snapshot is this JSON object, with keys sorted, no insignificant whitespace, and components sorted by key:

`{ "format": 1, "agents": [{ key, title, description, prompt, promptVersion, model, tools }], "artifacts": [{ key, title, format, schema, skeleton, approval, cascade, input, scope }], "tools": [{ key, title, description, inputSchema, method, url, headers, secretNames, tier }], "rules": [{ key, type, definition }], "flows": [...], "pipelines": [{ id, definition: <the engine's canonical definition JSON> }] }`

- The **content hash** is the lowercase hex SHA-256 of its UTF-8 bytes. Canvas positions, the pack title, the listing and secret **values** are not in it.
- Pack versions: `draft` (no version number, created by draft runs), `published` (`x.y.z`), `withdrawn`. `(pack_id, content_hash)` is unique among drafts; a published version always gets its own row.
- Version order is semver precedence on three numeric parts. Pre-release and build tags are not allowed (`VERSION_INVALID`).
- Draft versions with no runs are deleted after 30 days.

A rule's examples (FR-514) are not in the hash: they are tests, not behaviour.

**Examples.** Moving a node on the canvas doesn't change the hash. Changing one character of a prompt does. Replacing a tool's secret value doesn't. Renaming a secret does. Two packs built from the same export have equal hashes.

### 4.105 What a user pack may contain

A user pack's pipeline is an engine definition under these extra rules. Each failure is a diagnostic at the stage or field.

| Rule | Code |
| --- | --- |
| No `handler:`, `handlers:`, `requires: guard`, `validate: guard`, `veto: guard`, `stop: guard`, `aggregate.disagreement.guard`, `map.handler` or `reduce.handler`. Use the agent or phrase form, or from PR 4 the rule form (`rule:`, `compute:`, `fetch:`; §4.120) | `DEF_USER_PACK_CODE` |
| `tools:` names only the pack's own tools; `prompt:` only its own agents; `rule:`, `compute:` and `fetch:` only its own rules; artefact keys only its own templates | `DEF_USER_PACK_REFERENCE` |
| The pipeline id is `<key>` in the builder and in the snapshot; once published it is addressed as `<slug>.<key>` (listing, marketplace, consumer API, D-1.0.0-60); `<key>` can't equal an official pipeline id | `DEF_USER_PACK_REFERENCE` |
| `job_type`, `enqueue_on_enter`, `settings`, `concurrency.exclusive_jobs` and `status_changes` are not allowed | `DEF_USER_PACK_FIELD` |
| Limits: ≤ 60 stages counting branch stages; `map.max_items` ≤ 200; `map.max_parallel` ≤ 8; `conversation.max_turns` ≤ 40; `limits.revisions` ≤ 20; `on_invalid.max_attempts` ≤ 5 | `DEF_USER_PACK_LIMIT` |

Flows compile as follows:

| Flow kind | Engine construct |
| --- | --- |
| `conversation` | a stage with `conversation: { participants, opener, max_turns, stop: { phrase } }` |
| `debate` | `parallel: { branches, join: all }`, one branch per side, each a list of agent stages |
| `ensemble` | a stage with `fan_out: { agents }`, then an agent stage with `aggregate: { from }` |
| `map` | a stage with `map: { over, agent }` and optional `reduce: { agent }` |
| `variants` | a stage with `variants: { count, select: gate \| { agent } }` |

Everything else in the definition language (`routes`, `followups`, `outcomes`, `from_runs`, `loop`, `feedback`) is allowed in `yaml` mode and is checked by the existing validator.

### 4.106 Canvas document, compile and graph

A canvas document is `{ nodes: [{ id, type, position: { x, y }, data }], edges: [{ id, source, target, kind }] }`.

- Node `type`: `agent` (`data`: `agent`, `inputs[]`, `output`, `validators[]`, `onInvalid`, `veto`, `toolPolicy`), `gate` (`gateType`, `approves`, `modes[]`, `description`), `flow` (`flow`, `inputs[]`, `output`), `compute` and `fetch` (`rule`, `output`, optional `title`, `inputs[]` and `requires[]`; with no `inputs`, the stage reads the artefacts the rule requires, in declared order) and `end` (`status`: `completed` or `failed`). From PR 4 an agent node's `validators[]` and `veto` entries are an agent key or `{ rule: <key> }` (a check rule), and its `requires[]` holds `{ rule: <key> }` entries; these compile to `validate`, `veto` and `requires` in node order. Rules in follow-ups, `map`/`reduce`, a conversation's `stop` and an aggregate's `disagreement` stay YAML-only. A rule entry where the compiler can't use it (validators or veto on a non-agent node, `requires` on a gate, flow or end node) is `DEF_PARSE` on that node and isn't counted as a use. A YAML `compute` or `fetch` stage with no `inputs:` whose rule reads artefacts stays in YAML mode, with that reason given. Node ids are stage ids: `^[a-z][a-z0-9_]{1,39}$`.
- Edge `kind`: `success` (default), `reject` (from a gate to an earlier node), `veto` (from an agent to an earlier node or an `end`).
- **Compile** (`CanvasCompiler.Compile`, pure): stages are emitted in topological order of `success` edges, ties by `y` then `x` then id. `start` is the node with no incoming `success` edge. Each stage's `status` is its id with `generic: active`; an `end` node gives a status with `generic: completed` or `failed`. Triggers default to `manual`, then `webhook` when the start node reads an `input: true` artefact, then `schedule`; webhook and schedule take that artefact as `input`. Approval modes default to those the gates use (else `strict`), and `default_approval_mode` is the first of them. A validator agent is bound in the stage's `agents:` (`job_type: user-agent.<stage>.<agent>`). A `reject` edge's cap is `max_iterations` (default 3).
- **Structural diagnostics**: no start or more than one (`CANVAS_START`); a node unreachable from start (`CANVAS_UNREACHABLE`); a `success` cycle (`CANVAS_CYCLE`; loops go through `reject` or `veto` edges); a non-`end` node with no outgoing `success` edge (`CANVAS_DEAD_END`); a `reject` edge not from a gate, or to a node that isn't upstream (`CANVAS_EDGE`); an input artefact no upstream node produces and that isn't `input: true` or `scope: project` (`CANVAS_INPUT`).
- **Graph** (`DefinitionGraph.From`, FR-449) is the inverse for display. A gate is drawn on the stage it guards; a stage that is only an approval is a `gate` node. Parallel, fan-out, map, conversation and variants stages are group nodes holding their branches. A `loop:` is a `route` edge with its title and cap. `on_invalid` gives an `invalid` edge only for `then: fail`. Ends are nodes named after the definition's terminal statuses. Edge kinds are serialised in snake_case (`follow_up`). **Round trip:** for a definition `d`, if `Compile(Layout(From(d)))` has the same canonical JSON as `d`, the pipeline is editable in `canvas` mode; otherwise it is `yaml` mode (FR-459). Layout is deterministic (layered, left to right).

**Example.** Nodes `draft` (agent `writer`, inputs `[brief]`, output `post_draft`, validators `[editor]`, `onInvalid: { retry: 3, then: escalate }`), `review` (gate `post_approval`, approves `post_draft`, modes `[strict]`) and `done` (end, `completed`); edges `draft→review` (success), `review→done` (success), `review→draft` (reject). It compiles to a definition with `start: [draft]`; stage `draft` with `agent: { key: writer, prompt: writer }`, `inputs: [brief]`, `output: post_draft`, a validator agent `editor` and `on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }`; stage `review` with `gate: { type: post_approval, modes: [strict], approves: post_draft }` and `on_reject` to `draft` (`max_iterations: 3`); triggers `manual`, `webhook` and `schedule` with `input: brief`; statuses `draft` and `review` (active) and `done` (completed). Its graph has 3 nodes and 3 edges, and round-trips. The exact YAML is the golden file `Fixtures/canvas-review.pipeline.yaml`, which M92 adds and which must load with the existing loader.

Removing `review→done` gives `CANVAS_DEAD_END` at `review`. Adding `done→draft` (success) gives `CANVAS_EDGE` (an `end` has no outgoing edges).

### 4.107 HTTP tools

**Definition.** `method` is `GET`, `POST`, `PUT`, `PATCH` or `DELETE`. The URL is `https://<fixed host>[:443]/<path>?<query>`; `{name}` placeholders are allowed in the path and query only, each naming a top-level `string`, `number`, `integer` or `boolean` property of the input schema, and are percent-encoded. Headers are static; a header value may contain `{{secret.NAME}}`. `Host`, `Content-Length`, `Transfer-Encoding`, `Connection`, `Cookie` and `Proxy-*` can't be set. For methods with a body, the body is the JSON of the arguments not used in the URL.

**Tier.** The minimum tier is `read` for `GET`, `write` for `POST`, `PUT` and `PATCH`, and `destructive` for `DELETE`. The author may raise it, not lower it. `read` and `write` run when the stage's tool policy allows; `destructive` raises a `tool_approval` gate first (0.8.0 rules).

**Call rules** (`HttpToolRules`, pure, plus the executor):
1. Arguments are validated against the input schema. Invalid: the model gets an error result.
2. The host is resolved once. Every resolved address must be public: not loopback, private (10/8, 172.16/12, 192.168/16), link-local (169.254/16, fe80::/10), CGNAT (100.64/10), unique-local (fc00::/7), multicast, unspecified, or an IPv4-mapped form of those. The connection goes to the checked address (no second lookup). Port 443 only. Instance settings `Tools:Http:DeniedHosts` and `Tools:Http:AllowPrivateNetworks` (default `false`; `true` in Development) apply.
3. Redirects are not followed (a 3xx is returned as the result).
4. Timeout 10 s. Request body ≤ 64 KB. Response body read up to 256 KB; more gives an error result `TOOL_RESPONSE_TOO_LARGE`. `GET` is retried twice on a timeout or 5xx; other methods are never retried.
5. The result given to the model is `{ status, body }` (JSON parsed when the content type is JSON, else text), in a delimited data block. A non-2xx is a result, not a failure, with the body cut to 2,000 characters.
6. Secrets and `Authorization`-like header values are redacted from the recorded call, logs, timeline and the test response.
7. A stage makes at most the existing tool-call limit (`TOOL_LIMIT`).

| # | Tool | Arguments | Outcome |
| --- | --- | --- | --- |
| 1 | `GET https://api.acme.test/orders/{id}?expand={expand}` | `{ id: "A 1", expand: true }` | request to `/orders/A%201?expand=true`; result `{ status: 200, body }` |
| 2 | `POST https://api.acme.test/tickets`, header `Authorization: Bearer {{secret.TOKEN}}` | `{ title: "x" }` | body `{"title":"x"}`; the recorded call shows `Authorization: [redacted]` |
| 3 | `GET https://internal.acme.test/` resolving to `10.0.0.5` | `{}` | blocked: stage error `TOOL_CALL_BLOCKED`, no request sent |
| 4 | `GET https://169.254.169.254/latest/meta-data` | `{}` | refused when saved: 400 `VALIDATION` (literal non-public address) |
| 5 | `GET http://api.acme.test/` | | refused when saved: 400 `VALIDATION` (not HTTPS) |
| 6 | `GET https://api.acme.test/a` answering 302 to `https://evil.test/` | `{}` | result `{ status: 302 }`; no second request |
| 7 | `DELETE https://api.acme.test/orders/{id}` saved with `tier: read` | | refused when saved: 400 `VALIDATION` (below the minimum tier) |
| 8 | `DELETE …/orders/{id}` at run time | `{ id: "7" }` | `tool_approval` gate; request sent only after approval; a rejection gives the model a refusal result |
| 9 | `GET https://api.acme.test/big` answering 1 MB | `{}` | error result `TOOL_RESPONSE_TOO_LARGE` |
| 10 | `GET https://{host}/x` | | refused when saved: 400 `VALIDATION` (placeholder in the host) |

### 4.108 Listing visibility and invites

A user **may see** a listing when it isn't `withdrawn` and: it is `public`; or they are a member of the pack's engine project; or they are an admin; or it is `private` and their account's email is verified and equals an invited address. Comparison is case-insensitive on the whole address after trimming. No sub-address or dot rewriting is done. A listing the user may not see is 404 everywhere, including access requests.

An **access request** succeeds when the app's owner may see the listing as an invited or public viewer (membership or admin alone also counts) and the listing is `listed`.

Invites: `Ana@Acme.test`, `raj@acme.test`.

| Account email | Verified | Sees the private listing | Access request |
| --- | --- | --- | --- |
| `ana@acme.test` | yes | yes | granted |
| `raj@acme.test` | no | 404 | 404 |
| `raj+dev@acme.test` | yes | 404 | 404 |
| `eve@other.test` | yes | 404 | 404 |
| a Viewer of the pack's engine project, any email | — | yes | granted |
| `ana@acme.test`, listing `unlisted` | yes | yes (by direct link, not in browse) | 409 `PACK_NOT_LISTED` |

### 4.109 Scopes and access states

- A pack's scope is `pack:<slug>`, created at first publish and never renamed or reused. Official packs: `pack:coach`, `pack:careers`, `pack:studio`, `pack:forecasting`, `pack:markets`. One scope covers every version and pipeline of the pack.
- A grant is per (app, pack): `none → active` (request); `active → removed` (the app's owner); `removed → active` (request again); `active | removed → blocked` (the pack's Owner or an admin); `blocked → removed` (unblock; the app must request again); `active → revoked` (the pack is withdrawn, the owner's email leaves the invite list, or the listing turns private and the owner can no longer see it; any other loss of sight is refused at the consumer API, D-1.0.0-62); `revoked → active` (request again, if §4.108 allows).
- Only `active` carries the client's `scp:pack:<slug>` permission. The permission and the grant change in one transaction.

| From | Event | To | Token for that scope | Consumer API |
| --- | --- | --- | --- | --- |
| none | request (visible, listed) | active | issued | allowed |
| active | owner removes | removed | `invalid_scope` | 403 `ACCESS_REVOKED` |
| active | publisher blocks | blocked | `invalid_scope` | 403 `ACCESS_REVOKED` |
| blocked | request | blocked | — | 403 `ACCESS_BLOCKED` on the request |
| active | pack withdrawn | revoked | `invalid_scope` | 403 `ACCESS_REVOKED` |
| active | the owner can no longer see the listing (§4.108) | revoked | `invalid_scope` | 403 `ACCESS_REVOKED` |

### 4.110 Token requests

Client `c1` has active access to `pack:acme-triage` only. `pack:secret-pack` is a private pack `c1` can't see. `pack:nope` doesn't exist.

| Request (`grant_type=client_credentials`) | Response |
| --- | --- |
| `scope=pack:acme-triage` | 200, `scope: "pack:acme-triage"`, `expires_in: 1800`, `token_type: "Bearer"` |
| no `scope` | 200, no pack scope |
| `scope=pack:acme-triage pack:coach` | 400 `invalid_scope` (one scope not permitted fails the whole request) |
| `scope=pack:secret-pack` | 400 `invalid_scope`, same description as the next row |
| `scope=pack:nope` | 400 `invalid_scope` |
| wrong secret | 401 `invalid_client` |
| disabled app | 401 `invalid_client` |
| `grant_type=password` or `authorization_code` | 400 `unsupported_grant_type` |
| `scope=openid` | 400 `invalid_scope` |

### 4.111 Consumer API authorisation

Checks run in this order; the first that fails decides. "The pack" is the one in the path, or the run's pack for `/v1/runs/{runId}/…`.

| # | Check | Failure |
| --- | --- | --- |
| 1 | A Bearer token is present, signed by the issuer, unexpired, with the consumer audience | 401 `UNAUTHENTICATED`, `error="invalid_token"` |
| 2 | The token's client is an existing, enabled app | 403 `APP_DISABLED` |
| 3 | For run routes: the run is in one of this app's workspaces | 404 `NOT_FOUND` |
| 4 | The app has, or has ever had, a grant for the pack | 404 `NOT_FOUND` (an unknown or unseen pack looks the same) |
| 5 | The token carries `pack:<slug>` | 403 `INSUFFICIENT_SCOPE`, `error="insufficient_scope", scope="pack:<slug>"` |
| 6 | The grant is `active` and the pack isn't withdrawn | 403 `ACCESS_REVOKED` |

`GET /v1/workflows` needs only checks 1 and 2. Reads of an existing run need 1–6, so removing access also stops reads.

**Examples** (app `c1` as §4.110, run `r1` belongs to `c1`, run `r9` to another app):

| Call | Token scope | Result |
| --- | --- | --- |
| `POST /v1/workflows/acme-triage/runs` | `pack:acme-triage` | 201 |
| same | none | 403 `INSUFFICIENT_SCOPE` |
| `POST /v1/workflows/coach/runs` | `pack:acme-triage` | 404 (never granted) |
| `GET /v1/runs/r9` | `pack:acme-triage` | 404 |
| `GET /v1/runs/r1` after the publisher blocks `c1` | `pack:acme-triage` (still unexpired) | 403 `ACCESS_REVOKED` |
| any call, token expired | | 401 `UNAUTHENTICATED` |
| any call, token issued by another issuer or for another audience | | 401 `UNAUTHENTICATED` |

### 4.112 App workspaces and subjects

- A run started by an app lives in a project of kind `app`, the **workspace** for `(app, pack, subject)`. It is created on the first run for that triple, named `"<app name> / <slug> / <subject>"`, with the app's owner as Owner.
- `subject` is an app-chosen string matching `^[A-Za-z0-9._:@-]{1,128}$`, typically the app's own user or tenant id. Omitted means `default`. Tevrin treats it as an opaque label and never as an identity.
- Everything the engine scopes to a project is therefore scoped per subject: `scope: project` artefacts, `from_runs` windows, agent feedback and run concurrency. No engine query changes.
- An app has at most 10,000 workspaces per pack (429 `QUOTA_EXCEEDED`). `DELETE /api/apps/{id}/workspaces/{workspaceId}` (owner, in Tevrin) deletes a workspace and its runs; deleting the app deletes all of them.

**Example.** App `c1` starts `impulse-coach` runs with `subject: "u-17"` twice and `subject: "u-18"` once. Two workspaces exist. `u-17`'s second run reads the `athlete_profile` its workspace holds and the session logs of its first run, and nothing of `u-18`'s. `GET /v1/workflows/coach/runs?subject=u-17` returns 2 runs.

### 4.113 Idempotency, rate limits and quotas

- **Idempotency.** `Idempotency-Key` (1–128 visible ASCII characters) on `POST /v1/workflows/{slug}/runs`. For 24 hours, the same app, key and request body return the first response's run with 200 and `Idempotency-Replayed: true`. The same key with a different body is 409 `IDEMPOTENCY_CONFLICT`. Bodies are compared by SHA-256 of the raw bytes. Without the header, every call starts a run.
- **Rate limit.** 120 requests per minute per client across `/v1` (fixed window); over it, 429 `RATE_LIMITED` with `Retry-After`.
- **Quotas.** At most 10 active runs per app, and 1,000 run starts per app per day (UTC); over either, 429 `QUOTA_EXCEEDED`, naming the quota. Run concurrency per pipeline stays as the definition says (`RUN_ALREADY_ACTIVE`).
- All four numbers are options (`Consumer:Limits:*`), validated at start-up.

**Examples.** Key `k1` with body B at 10:00 → 201, run `r1`. Key `k1`, body B at 10:05 → 200, `r1`, replayed. Key `k1`, body B′ → 409. Key `k1`, body B, 25 hours later → 201, run `r2`. With 10 active runs, another start → 429 `QUOTA_EXCEEDED` (`activeRuns`).

### 4.114 App webhook events

Events: `run.started`, `run.completed`, `run.failed`, `run.cancelled`, `run.vetoed`, `gate.pending`, `gate.decided`, `input.required`. The body is `{ id, type, createdAt, app: { id, clientId }, workflow: { slug, version }, run: { id, pipeline, status, subject }, gate?: { id, type, stage } }`. It carries no artefact content: the app reads that through the API.

Headers: `X-Tevrin-Signature: t=<unix seconds>,v1=<hex HMAC-SHA256(secret, "<t>.<raw body>")>`, `X-Tevrin-Delivery: <id>`, `X-Tevrin-Event: <type>`. Verification is 0.8.0 §4.72 unchanged (300 s tolerance; the previous secret is accepted for 24 hours after a rotation).

Delivery: a 2xx within 10 s is success. Otherwise it retries after 1 min, 5 min, 30 min, 2 h and 12 h, then is marked failed. A webhook with 20 consecutive failed deliveries is paused and the owner notified. Deliveries are kept 30 days.

### 4.115 LLM credentials by project kind

| Project kind | Provider and model | Credential |
| --- | --- | --- |
| `sdlc`, `engine` | the project's LLM settings, as today | as today |
| `app` | the app's LLM binding; an agent's `model` preference applies only if the binding's provider offers it, else the binding's model | the app owner's connection named in the binding |

A missing or unusable binding refuses the start (409 `PROVIDER_NOT_CONFIGURED`). A credential that fails later fails the stage with the existing `CREDENTIAL_INVALID`, and the owner sees it on the app's runs page. The publisher's connections are never read for another user's run.

### 4.116 File-size ratchet

`check-file-size.sh` counts lines of tracked `.cs`, `.ts` and `.tsx` files, excluding `Migrations/`, `src/api/generated/`, `*.Designer.cs`, snapshots and golden files. The limit is **600** lines. `scripts/ci/file-size-allowlist.txt` lists the files over the limit at the start of 1.0.0 with their line counts. The check fails when a file not on the list exceeds 600, or a listed file exceeds its recorded count. A listed file that drops to 600 or below must be removed from the list (the check says so). The list can only shrink.

**Examples.** New `Foo.cs` with 601 lines: fail. Listed `ReviewJob.cs` (949) at 949: pass; at 950: fail; at 580 and still listed: fail ("remove from the allowlist").

### 4.117 Formula language

**Values:** `null`, booleans, numbers (decimal, 28 significant digits), strings, lists, maps. JSON numbers are read as decimals, never as doubles. There is no date type: dates are ISO 8601 strings handled by functions.

**Syntax:** literals; names of inputs; `a.b`, `a["k"]`, `a[0]`; `+ - * / %`; `== != < <= > >=`; `&& || !`; `cond ? x : y`; `x in list`; list `[…]` and map `{ "k": v }` literals; calls `f(x, y)`; and the macros `list.all(x, cond)`, `list.exists(x, cond)`, `list.map(x, expr)`, `list.filter(x, cond)`. `+` also joins two strings or two lists.

**Semantics:**
- Field or index access on `null`, a missing key, or an index out of range gives `null`. This matches the packs' tolerant readers.
- `==` compares by value. Ordering comparisons with `null`, or between different types, are `false`.
- Arithmetic on anything but numbers, division by zero, and a macro on a non-list are evaluation errors (`FORMULA_EVAL`).
- `&&`, `||` and `? :` evaluate only the side they need.
- Evaluation is deterministic: no clock, no randomness. `now` is an input the engine supplies.

**Limits:** source ≤ 2,000 characters; nesting depth ≤ 32; ≤ 100,000 steps per evaluation (one per node visited and per macro iteration); a string ≤ 100,000 characters; a result ≤ 256 KB as JSON; an expression tree ≤ 256 levels high (so long `a + b + …` chains can't exhaust the stack); ≤ 10,000,000 units of work per evaluation (characters read or built, list items built); `range` ≤ 10,000 items; any value a formula builds ≤ 1 MB as JSON, counting a shared value once per place it appears (inputs aren't held to this). Exceeding one is `FORMULA_LIMIT`. Building a list or map, comparing values (`==`, `in`, `distinct`) and `to_text` charge their full size to the work budget. A call with the wrong number of arguments is `FORMULA_SYNTAX`; text functions read `null` as empty text (as the packs' readers do: `lower(null)` is `""`, `numbers(null)` is `[]`); dates never read the clock (`now` is an input).

**Errors:** `FORMULA_SYNTAX` and `FORMULA_UNKNOWN_NAME` are found when the rule is saved, with a position. `FORMULA_EVAL` and `FORMULA_LIMIT` happen at run time: in a check they become the finding `<rule key>: <error>` (the attempt is rejected, as a guard's `FormatException` is today); in a computation or data source they fail the stage.

| Formula | Inputs | Result |
| --- | --- | --- |
| `1 + 2 * 3` | | `7` |
| `0.1 + 0.2 == 0.3` | | `true` (decimal) |
| `job.salary.max` | `job = { "title": "x" }` | `null` |
| `job.salary.max > 50000` | same | `false` |
| `size(m.evidence) > 0` | `m = { "evidence": [] }` | `false` |
| `max(ps) - min(ps)` | `ps = [0.40, 0.55, 0.70]` | `0.30` |
| `max(ps) - min(ps) >= 0.25` | same | `true` |
| `round(100 * sum(rs.map(r, r.w * r.m)) / sum(rs.map(r, r.w)), 0)` | `rs = [{w:3,m:1},{w:3,m:0.5},{w:1,m:0}]` | `64` (450 / 7 = 64.28…) |
| `rs.filter(r, r.kind == "must" && r.m == 0).map(r, r.id)` | two musts, one with `m` 0 and id `r2` | `["r2"]` |
| `x > 3 ? "high" : "low"` | `x = 2` | `"low"` |
| `1 / 0` | | `FORMULA_EVAL` |
| `"a" * 2` | | `FORMULA_EVAL` |
| `range(1000).map(i, range(1000).map(j, i * j))` | | `FORMULA_LIMIT` (steps) |
| `while (true) {}` | | `FORMULA_SYNTAX` |
| `foo(1)` | | `FORMULA_UNKNOWN_NAME` |

### 4.118 Function catalogue

| Group | Functions |
| --- | --- |
| Numbers | `round(x, places)` (half away from zero, as every pack rounds today), `fixed(x, places)` (the same, written with trailing zeros kept), `abs`, `floor`, `ceil`, `min(list)`, `max(list)`, `sum(list)`, `mean(list)`, `stdev(list)` (sample), `sqrt`, `ln` |
| Lists and maps | `size`, `range(n)` (0 to n−1, n ≤ 10,000), `distinct`, `sort(list)`, `sort_by(list, key)` (stable), `reverse`, `first`, `last`, `take(list, n)`, `flatten`, `keys`, `values`, `has(map, key)` |
| Text | `lower`, `upper`, `trim`, `length`, `contains`, `starts_with`, `ends_with`, `split`, `join`, `truncate(text, n)`, `words(text)` (whitespace-split count), `matches(text, pattern)`, `normalise(text)` (0.9.0 §4.89: curly quotes and dashes made straight, whitespace collapsed, lower-case), `slug(text)`, `numbers(text)` (0.9.0 §4.80), `numbers(text, { "skip_windows": true })` (0.9.0 §4.90: leaves out lengths of time such as "30-day"), `contains_phrase(text, phrase)` (whole words, case-insensitive), `url_identity(url)` (0.9.0 §4.78's normalised URL) |
| Dates | `date(text)` (the calendar date of an ISO date or date-time, in its own offset), `days_between(a, b)`, `hours_between(a, b)`, `add_days(date, n)` |
| JSON | `parse_json(text)` (`null` when it doesn't parse), `to_text(value)` |

Each function's exact behaviour is the code it replaces, and the tests of that code move with it. Where the table below and that code disagree, the code's existing tests win and this table is corrected. `sqrt` and `ln` compute in double precision, as the markets pack does today.

| Call | Result |
| --- | --- |
| `round(2.5, 0)`, `round(-2.5, 0)`, `round(0.125, 2)` | `3`, `-3`, `0.13` |
| `fixed(0.25, 3)` written to JSON | `0.250` |
| `mean([0.40, 0.55, 0.70])` | `0.55` |
| `numbers("Cut costs by 40% across 3 teams")` | `[40, 3]` |
| `numbers("1,200 users")` | `[1200]` |
| `numbers("a 30-day trial for 5 users", { "skip_windows": true })` | `[5]` |
| `normalise("Hello   World")` | `"hello world"` |
| `slug("Why Rust? (Part 2)")` | `"why-rust-part-2"` |
| `words("one two  three")` | `3` |
| `days_between("2026-03-01", "2026-03-22")` | `21` |
| `parse_json("[\"Yes\",\"No\"]")` | `["Yes", "No"]` |

### 4.119 Check kinds

Every check has `kind`, optional `id`, optional `when` (skip the check unless true) and `message`. In a message, `{name}` inserts a formula's value and `{path}` the document path of the item (`experience[0].bullets[1]`). A finding reads `<id>: <message>`, or the message alone when the check has no `id`. A formula error stops the rule: the findings already made are kept and `<rule key>: <error>` is added. A `conversation.stop` rule stops the conversation when it returns no findings. A rule holds at most 20 inputs and 20 checks (§4.105). A message as written is at most 500 characters (longer is `FORMULA_LIMIT` when the rule is checked). A message as rendered is cut at 1,000 characters, ending in `…`. A rule returns at most 500 findings; past that the evaluation is `FORMULA_LIMIT`. An official pack's rule examples run when the pack registers, as a user pack's do when it is validated.

| Kind | Parameters | Finding when |
| --- | --- | --- |
| `require` | `that` (condition) | `that` is false |
| `each` | `over` (list), `as`, optional `where`, `that` | for each item passing `where`, `that` is false |
| `references` | `ids` (list formula), `in` (list formula of valid ids), optional `over` and `as` to check per item | an id isn't in the valid list (one finding per missing id, as `{id}`) |
| `unique` | `values` (list formula) | a value occurs more than once (one finding per value, with its count) |
| `quote_in_source` | `over`, `as`, `quote`, `source` (formulas), optional `min` and `max` length | the normalised quote is outside the length range, or isn't a substring of the normalised source |
| `numbers_grounded` | `over`, `as`, `text`, `sources` (list of texts or numbers), optional `skip_windows`, `allow_absolute` | a number in `text` isn't among the sources' numbers (each unsupported value reported once, as `{value}`) |
| `banned_phrases` | `texts` (list formula), `phrases` (list formula) | a phrase occurs in a text, case-insensitively |
| `length` | `value` (text or list), `unit` (`characters`, `words`, `items`), `min`, `max` | the length is outside the range |

**Example rule** (`citations`, used on a `validate:`):

```yaml
key: citations
type: check
inputs:
  script: output
  notes: { artifact: research_notes }
checks:
  - id: S1
    kind: each
    over: script.lines
    as: l
    where: l.kind == "claim"
    that: size(l.factIds) > 0
    message: "{path} is a claim with no fact"
  - id: S2
    kind: references
    over: script.lines
    as: l
    ids: l.factIds
    in: notes.facts.map(f, f.id)
    message: "{path} cites {id}, which isn't in the research notes"
  - id: S3
    kind: numbers_grounded
    over: script.lines
    as: l
    where: l.kind == "claim"
    text: l.text
    sources: notes.facts.filter(f, f.id in l.factIds).map(f, f.claim)
    skip_windows: true
    message: "{path} states {value}, which its facts don't support"
```

With notes holding `f1` ("Revenue grew 12% in 2025") and `f2`:

| Script lines | Findings |
| --- | --- |
| claim "Revenue grew 12% in 2025" citing `[f1]` | none |
| claim "Revenue grew 15%" citing `[f1, f9]`; then claim "It was a good year" citing `[]` | `S1: lines[1] is a claim with no fact`, then `S2: lines[0] cites f9, which isn't in the research notes`, then `S3: lines[0] states 15, which its facts don't support` |
| opinion "I think 99% agree" citing `[]` | none (S1 and S3 apply to claims only) |

### 4.120 Rules in definitions: inputs, computations and data sources

**Where a rule may be named**

| Place | 0.9.0 form | Rule form |
| --- | --- | --- |
| `validate:`, `requires:`, `veto:` entries | `{ guard: <pack>.<name> }` | `{ rule: <key> }` (a check rule) |
| `conversation.stop`, `aggregate.disagreement` | `{ guard: … }` | `{ rule: <key> }` |
| a handler stage, a follow-up stage, `map`, `reduce` | `handler: <pack>.<name>` | `compute: <key>` or `fetch: <key>` |

A `veto` or `requires` rule vetoes or blocks when it returns any finding. A `disagreement` rule's findings are stored as a warning, as today. Using a rule of the wrong type, or an input a place can't supply (`aggregate` outside an aggregating stage, `output` on a `requires`), is `DEF_RULE_INPUT`.

**Inputs** (`inputs:` on a rule, written `name: source`):

| Source | Value |
| --- | --- |
| `output` | the stage's output, parsed when it is JSON |
| `{ artifact: <key> }` | the run's current version; add `version: pinned` for the pinned project-scope version, `version: all` for every locked or superseded version in order, `optional: true` to allow `null` |
| `{ from_runs: { pipeline, artifact, window, status, with_outcomes } }` | the 0.8.0 list: items `{ label, content, outcomes? }` |
| `aggregate` | the branch outputs: items `{ label, content }` |
| `outcomes` | the run's current scores: items `{ metric, branch, value, score }` |
| `run` | `{ id, startedAt }` |
| `now` | the engine's clock, as an ISO string |
| `{ validator_warnings: <artifact key> }` | the warnings the validator agents recorded for that artefact's current version |

A compiled guard or handler declares the same inputs where it is named: `{ guard: <pack>.<name>, inputs: { … } }`, or `handler: { name: <pack>.<name>, inputs: { … } }` on a stage, `map` or `reduce`. It reads them as one JSON object (`DeclaredInputsFact`); a missing optional input is `null`, and a missing required one fails the stage with `SOURCE_ARTIFACT_MISSING`. A guard or handler with no `inputs:` gets exactly what it got in 0.9.0, and a `{ name }`-only handler hashes as the plain name.

**A computation:**

```yaml
key: fit-score
type: compute
inputs:
  job: { artifact: job }
  fit: { artifact: fit_assessment }
let:
  rows: >
    job.requirements.map(r, { "id": r.id, "kind": r.kind,
      "w": r.kind == "must" ? 3 : 1,
      "m": fit.matches.filter(x, x.requirementId == r.id)
              .map(x, x.status == "met" ? 1 : x.status == "partial" ? 0.5 : 0) })
  score: >
    round(100 * sum(rows.map(r, r.w * (size(r.m) > 0 ? first(r.m) : 0)))
              / sum(rows.map(r, r.w)), 0)
  must_missing: >
    rows.filter(r, r.kind == "must" && (size(r.m) == 0 || first(r.m) == 0)).map(r, r.id)
  raw_band: 'score >= 75 ? "strong" : score >= 60 ? "good" : score >= 40 ? "weak" : "poor"'
output:
  format: indented
  value:
    score: score
    band: 'size(must_missing) > 0 && (raw_band == "strong" || raw_band == "good") ? "weak" : raw_band'
    mustMissing: must_missing
```

- `let` names are evaluated in order, each once, and may use the ones above them.
- `output.value` is a tree whose leaves are formulas. Keys are written in the order given. `format` is `indented` (2 spaces, `\n`) or `compact`.
- All formulas in one rule share one 100,000-step budget.
- The example shows the shape. The real `fit-score` rule must write every field the compiled handler writes today (the counts and `dealBreakersHit` too), which the parity rule checks.

A follow-up computation adds, for example, `wait_when: '!market.closed || market.resolution == null'` and `outcomes: [{ metric: desk, value: 'market.resolution == "yes" ? 1 : 0', when: 'market.resolution != "void"' }]`.

**A data source:**

```yaml
key: polymarket-market
type: fetch
inputs:
  request: { artifact: forecast_request }
base: secret("BASE_URL")
requests:
  - name: market
    path: "/markets/slug/{slug}"
    params: { slug: request.market }
    not_found: [404]
shape:
  slug: market.slug
  question: market.question
  outcomes: parse_json(market.outcomes)
```

- A request's URL is `base` + `path`. `base` is a fixed `https://host` string, or, in an official pack only, `secret("NAME")` so an operator can point it at another base URL (a user pack's `base` is always fixed text, so its hosts can be confirmed). The host can't come from a run's data, and a path or query value of `.` or `..` is refused.
- `{name}` placeholders fill the path and query only, from `params`, and are percent-encoded.
- Header values may be `secret("NAME")` or fixed text.
- Each response is parsed as JSON and is available to later requests and to `shape` under its `name`. A response that isn't JSON is `FETCH_UNAVAILABLE`. With no `shape`, the output is `{ <name>: <response> }` for each request.
- Header names are unique ignoring case. A secret a data source uses is a use of that secret like a tool's: setting it confirms the data source's host, it is listed with its users, and readiness flags it when unset. Secret values are redacted from the run log, the stored artefact and the tester's output and trace.
- `error_codes: { not_found, unavailable }` on an official pack's rule maps the `FETCH_*` codes to the pack's own (such as `MARKET_DATA_NOT_FOUND`); a user pack rule with `error_codes` is `DEF_USER_PACK_FIELD`.
- The rule tester runs a data source offline on a saved example's recorded `responses`. On pasted inputs it sends real requests under the tool tester's safeguards (FR-457): the same rate limit (`ToolTestPerMinute`), an audit event `PACK_RULE_TESTED` naming the rule, host, outcome and error code, and the same address and secret checks.
- The same rule may be named by several stages of one pipeline.

### 4.121 Converting the official packs, and the parity rule

**Parity rule.** A guard or handler may be replaced by a rule only if every existing test of it (the pack's unit tests, the integration tests and the golden files) passes with **its assertions unchanged**. Only the way a test invokes the unit may change. Findings must match in text and order, and artefacts byte for byte. An item that can't meet this stays compiled, and that is an acceptable result.

| Pack | Item | Does | Plan |
| --- | --- | --- | --- |
| coach | `velocity-load-rules` | R1–R5: weekly volume, hard-session spacing, taper windows, rest days | **Stay.** Bucketing sessions into weeks needs state a formula doesn't have. Reads its inputs through FR-509 |
| careers | `master-cv-valid` | M1–M3: id format and uniqueness, contact present | **Convert** (check) |
| careers | `duplicate-posting` | D1: the same posting within 180 days, by normalised URL | **Try** (check with `url_identity` and `from_runs`). It needs runs of every status but cancelled, and the tie-break by run id |
| careers | `fit-evidence` | E1–E3: each requirement matched once, evidence present and real | **Convert** (check) |
| careers | `fit-score` | the weighted score and bands | **Convert** (compute; §4.120) |
| careers | `fit-threshold` | F1–F2: score below the minimum, deal-breakers | **Convert** (check) |
| careers | `cv-traceability` | T1–T7: every line cites real items, numbers grounded, fields equal the master CV | **Try** (check). T5's "number texts per item kind" and the per-field findings of T3 and T7 are the risk |
| careers | `letter-traceability` | L1–L4 | **Try** (check for L1, L2, L4). L3's applying-phrase search stays compiled unless it fits `contains_phrase` exactly |
| careers | `render-application` | the application pack Markdown (golden file) | **Stay** |
| careers | `track` | the application record | **Convert** (compute) |
| careers | `digest-stats` | statuses, rates and means over 30 days of runs | **Try** (compute over `from_runs`) |
| studio | `brief-limits` | total source length ≤ 200,000 | **Convert** (check) |
| studio | `repeat-topic` | V1: the same topic slug within 365 days | **Try** (check with `slug` and `from_runs`). Its window uses completion time and leaves out vetoed runs |
| studio | `research-grounding` | R1–R4: fact ids, verbatim quotes, grounded numbers | **Convert** (check) |
| studio | `script-traceability` | S1–S6: cited claims, grounded numbers, runtime, banned phrases | **Convert** (check; §4.119's example is S1–S3) |
| studio | `package-rules` | P1–P3: lengths, grounded numbers, banned phrases | **Convert** (check) |
| studio | `render` | the production pack Markdown (golden file) | **Stay** |
| forecasting | `market-snapshot` | reads the market and its event from Polymarket | **Try** (fetch + shape). Parsing a slug or URL, and inferring the resolution, are the risk |
| forecasting | `market-open` | O1–O3: closed, not binary, ends within 24 h | **Convert** (check) |
| forecasting | `market-price` | reads the Yes price | **Try** (fetch + shape) |
| forecasting | `news-grounding` | N1–N3 | **Convert** (check) |
| forecasting | `combine` | mean, spread, edge, stance | **Convert** (compute over `aggregate`; uses `fixed`) |
| forecasting | `spread` | S1: the disagreement warning | **Convert** (check) |
| forecasting | `resolve` | daily: wait, or record 1 or 0 for forecasters, desk and market | **Try** (fetch + compute with `wait_when` and `outcomes`) |
| forecasting | `calibration-stats` | mean Brier per forecaster, skill, tenths buckets | **Try** (compute over `from_runs`) |
| markets | `price-snapshot` | reads bars and the asset from Alpaca; moving averages, volatility, 52-week range | **Try** for the two requests (fetch). The statistics stay compiled unless a computation matches them exactly |
| markets | `universe` | U1–U3: tradable, not restricted, enough bars | **Convert** (check) |
| markets | `case-grounding` | C1–C3 on five artefact kinds: refs resolve, numbers grounded | **Try** (one check rule per artefact, with `allow_absolute`) |
| markets | `risk-limits` | K1–K5: position, sector, stop, conviction, shorts | **Convert** (check) |
| markets | `record` | the decision record | **Convert** (compute; uses `truncate`) |
| markets | `grade` | daily: returns after 1, 5 and 20 trading days | **Try** (fetch + compute). Counting completed sessions is the risk |

That is 16 **Convert**, 12 **Try** and 3 **Stay**. The column is the plan. What 1.0.0 shipped is in PROGRESS.md: 10 items converted (careers master-cv-valid, fit-threshold, fit-score and track; studio brief-limits; forecasting market-open, combine and spread; markets universe and record) and the rest compiled. Six **Convert** items stayed compiled under D-1.0.0-58 (careers fit-evidence; studio research-grounding, script-traceability and package-rules; forecasting news-grounding; markets risk-limits), no **Try** item passed, and both market data adapters remain. If every Try item of a desk passes, its adapter in `Tevrin.Infrastructure/MarketData` has no caller left and is deleted with its tests, whose recorded fixtures move to the data source's tests (D-1.0.0-51). The host context providers (`STAGE_ID`, `SIDE`, `GRADES`) and the validator agents' job types stay compiled.

**Aliases** (FR-519). A converted name maps to its rule: `careers.fit-score → fit-score`. A 0.9.0 definition that says `handler: careers.fit-score` runs the `fit-score` computation with the inputs the rule declares.

**Example.** Take `careers.fit-threshold`. After conversion, `FitGuards.cs` no longer has `FitThresholdGuard`; its unit tests call the rule through the pack's test helper with the same inputs and assert the same finding strings; and the careers integration tests pass unedited. Had one finding's text differed by a character, the item would have stayed compiled.

### 4.122 Which secret value a run uses

A **use** of a secret is a tool header or a data source header or `base` that names it. The **hosts** of a secret in a pack version are the hosts of every use of it in that version.

For one secret and one run:

| Run is in | `provided_by` | Consumer's value | Value used |
| --- | --- | --- | --- |
| the publisher's engine project | any | — | the publisher's; if none, the call fails as an unset secret does today |
| an app workspace | `publisher` | — | the publisher's |
| an app workspace | `either` | set and confirmed for the version's hosts | the consumer's |
| an app workspace | `either` | not set | the publisher's |
| an app workspace | `either` | set, but not confirmed for a host the version uses | refused: `SECRET_REQUIRED` (never a silent fall back to the publisher's) |
| an app workspace | `consumer` | set and confirmed | the consumer's |
| an app workspace | `consumer` | not set, or not confirmed for a host | refused: `SECRET_REQUIRED` |

- A consumer's value is **confirmed** for the set of hosts shown when it was saved. A version whose hosts for that secret are a subset of the confirmed set needs nothing more.
- The check runs when a run starts, against the version the run pins. A secret that no stage of that pipeline can reach doesn't block the start.
- If a value is removed while a run is active, a later call that needs it fails the stage with `SECRET_REQUIRED`, and the owner can set it and retry the stage.
- Changing `provided_by` takes effect in the next published version, because it is part of the snapshot.

**Example.** Pack `acme-triage` 1.0.0 has `CRM_TOKEN` (`consumer`), used by tool `lookup` at `api.acme.test`, and `GEO_KEY` (`either`), used by a data source at `geo.example`. App `c1` set `CRM_TOKEN` (confirmed `api.acme.test`) and no `GEO_KEY`. A run uses the consumer's `CRM_TOKEN` and the publisher's `GEO_KEY`. App `c2` set neither: its start is refused, naming `CRM_TOKEN` only. Version 1.1.0 adds a tool that sends `CRM_TOKEN` to `hooks.acme.test`: `c1`'s start on 1.1.0 is refused until its owner confirms `hooks.acme.test`, and its start with `version: "1.0.0"` succeeds.

### 4.123 Web sign-in flow

```mermaid
sequenceDiagram
  autonumber
  actor U as Browser
  participant W as web + api (tevrin.benfielder.com)
  participant A as auth (auth.tevrin.benfielder.com)
  U->>W: GET /home (no tevrin.auth)
  W-->>U: /login?returnUrl=/home → 302 /api/auth/signin?returnUrl=/home
  W-->>U: 302 /connect/authorize?client_id=tevrin-web&response_type=code&scope=openid email profile&redirect_uri=…/api/auth/oidc/callback&state&nonce&code_challenge&code_challenge_method=S256
  U->>A: GET /connect/authorize (no tevrin.idp)
  A-->>U: 302 /account/signin?ReturnUrl=/connect/authorize?…
  U->>A: POST /account/signin (email, password, antiforgery)
  A-->>U: Set tevrin.idp · 302 /connect/authorize?…
  A-->>U: 302 …/api/auth/oidc/callback?code&state
  U->>W: GET /api/auth/oidc/callback
  W->>A: POST /connect/token (code, verifier, client secret)
  A-->>W: id_token
  W-->>U: Set tevrin.auth + XSRF · 302 /home
```

**Authorize requests**

| Request | Result |
| --- | --- |
| `tevrin-web`, a registered `redirect_uri`, an `S256` challenge, a valid `tevrin.idp` | 302 to the `redirect_uri` with `code` and `state` |
| the same with no `tevrin.idp`, or with `prompt=login` | the Sign in page, then as above |
| `prompt=create` and no `tevrin.idp` | the Create an account page, then as above |
| `prompt=create` with a valid `tevrin.idp` | as the first row: no second account |
| an unregistered `redirect_uri` | the Error page on `auth`; no redirect (`invalid_request`) |
| no `code_challenge`, or `code_challenge_method=plain` | 302 to the `redirect_uri` with `error=invalid_request` |
| a developer app's `client_id` | 302 with `error=unauthorized_client`; registered redirect URIs don't exist for apps, so in practice the Error page |
| `tevrin.idp` whose user is now locked out or deleted, or whose security stamp changed | the session ends; the Sign in page |

- A code is single use, lasts 5 minutes, and is bound to the client, the `redirect_uri` and the PKCE verifier. A second redemption gives `invalid_grant`.
- The web app's `returnUrl` passes `ReturnUrls.Sanitize`: only a local path. It can't start with `//` or `/\`, and it can't be `/login`, `/register` or `/api…`. Anything else becomes `/home`.
- `auth`'s `ReturnUrl` is used only when it is a local path starting `/connect/authorize?`.

**Examples.**
- `returnUrl=/build/42?tab=gates` comes back to `/build/42?tab=gates`.
- `returnUrl=//evil.example/x` lands on `/home`.
- `/account/signin?ReturnUrl=https://evil.example` signs in but shows "You're signed in. Go to Tevrin", linking to `App:PublicBaseUrl`.
- A browser holding a 13-day-old `tevrin.idp` and no `tevrin.auth` opens `/home`. It goes through the flow without a form and comes back signed in.

### 4.124 Build project routes

| Old path | New path |
| --- | --- |
| `/projects` | `/build` |
| `/projects/new` and other fixed segments (for example `/projects/import`) | `/build/new`, `/build/import` |
| `/projects/{id}` | `/build/{id}` |
| `/projects/{id}/{rest…}?{query}` | `/build/{id}/{rest…}?{query}` |

- A redirect matches whole segments only. `/projects` and `/projects/…` are redirected; `/projectsx` and `/api/projects…` are not.
- The redirect is 308 and keeps the query string. The fragment stays in the browser.
- A path that no longer exists under `/build` (for example the removed `/projects/{id}/pipeline`, FR-447) is redirected and then gets the not-found page, so there is one rule.

**Example.** `/projects/0193b2/artifacts/spec?version=3` redirects to `/build/0193b2/artifacts/spec?version=3`.

### 4.125 Sign-in tickets

A ticket hands a Git-host sign-in done in `api` to `auth` without `auth` holding `api`'s keys (D-1.0.0-74).

- **The ticket** is 32 random bytes, base64url, made by `api`. It is stored only as a SHA-256 hash, with:
  - `purpose` (`sign_in` or `link`), `user_id` and `idp`
  - `binding_hash` and `return_url`
  - `created_at`, `expires_at` (60 s later), `used_at?` and `confirmed_at?`
- **The binding.** Before sending the browser to `api`, `auth` sets `tevrin.idp.bind`: a random value, HttpOnly, SameSite=Lax, path `/account`, 10 minutes. It passes SHA-256 of that value as `idpBinding`. At redemption, the hash of the cookie must equal the ticket's `binding_hash`. So a ticket made in someone else's browser can't sign in this one (login CSRF).
- **Redemption.** `GET /account/external?ticket=…` on `auth`:

| Ticket | Binding cookie | Result |
| --- | --- | --- |
| `sign_in`, unused, not expired | matches | the ticket is used; `tevrin.idp` is set (`amr=ext`, `idp`); 302 to `return_url` |
| any purpose, already used | any | Error: "This sign-in link has already been used. Sign in again." |
| any, expired | any | Error: "This sign-in link has expired. Sign in again." |
| any, valid | missing or different | the ticket is used (burned); Error: "We couldn't finish signing you in. Sign in again." |
| unknown | — | the same Error, and the attempt counts toward the per-IP limit (10 a minute) |
| `link`, unused, not expired | matches | the "Link <host> to your account" page: the matched account's email and a password field |
| `link`, password right | — | the Git-host login is added to that account, `confirmed_at` is set, `tevrin.idp` is set, and the browser goes to `api`'s `/api/auth/{host}/link/complete?ticket=…` |
| `link`, 3 wrong passwords | — | the ticket is used; Error; the account's normal lockout counts these failures |

- **Link completion.** `api`'s link-complete route accepts only a confirmed, unexpired `link` ticket whose `user_id` matches its pending external cookie. It then saves the connection, clears the cookie and redirects to `/api/auth/signin?returnUrl=…`.
- `auth`'s daily pruning service deletes tickets more than a day old.

**Example.** A new user presses "Continue with GitHub" at 10:00:00 and finishes on GitHub at 10:00:20. `api` creates the account and a `sign_in` ticket expiring at 10:01:20, and the browser redeems it at 10:00:21: signed in. If someone copies the ticket URL into another browser at 10:00:30, it has no binding cookie, and the ticket is already used, so they see the "already been used" error.

### 4.126 Segment indicator (FR-553)

The mark has six segments, numbered 0 to 5 clockwise from the top-right segment (the signal segment of FR-551). A run's indicator state comes from:
- `n`, the number of stage nodes in its definition graph (not start or end)
- `c`, the number of its stages that are completed or skipped, capped at `n`
- the §4.127 run word

**The rules:**
- **Unknown progress** (`n` = 0 or not loaded): the indeterminate loader.
- **Done:** all six segments done.
- **Otherwise,** `k = min(floor(6 × c / n), 5)`. Segments 0 to k−1 are done and segment k is current. The rest are pending, except when Failed: then segment k is failed.
- **Current while Running:** pulses (opacity, 1.2 s).
- **Current while waiting** (Waiting for you, Waiting for approval or Waiting for input): steady. The pause is the gate.
- **Cancelled:** done segments as computed, and no current segment.

| n | c | Run word | Done | Current | Failed | Pending |
| --- | --- | --- | --- | --- | --- | --- |
| 8 | 0 | Running | — | 0 | — | 1–5 |
| 8 | 3 | Running | 0–1 | 2 | — | 3–5 |
| 8 | 7 | Waiting for you | 0–4 | 5 (steady) | — | — |
| 3 | 2 | Running | 0–3 | 4 | — | 5 |
| 8 | 8 | Running (a loop re-entered a stage) | 0–4 | 5 | — | — |
| 8 | 3 | Failed | 0–1 | — | 2 | 3–5 |
| 8 | 3 | Cancelled | 0–1 | — | — | 2–5 |
| 5 | 5 | Done | 0–5 | — | — | — |
| 0 | 0 | Running | indeterminate loader | | | |

**The tab's icon:**
- Waiting for you → `favicon-waiting.svg`
- Running, Waiting for approval or Waiting for input → `favicon-running.svg`
- Failed → `favicon-failed.svg`
- Done → `favicon-done.svg`
- Cancelled, or leaving the page → the default icon

### 4.127 Status vocabulary (FR-565)

"Can act" means the viewer's role may decide that gate, or supply that input, as the gate inbox already computes. The **filled** style is the signal colour with a hand icon. It's used only for "Waiting for you".

| Source | Value | Word | Style |
| --- | --- | --- | --- |
| Engine run | `active`, `running` | Running | info, pulsing dot |
| Engine run | `waiting_on_gate` | Waiting for you (can act) · Waiting for approval | filled · neutral |
| Engine run | `waiting_on_input` | Waiting for you (can act) · Waiting for input | filled · neutral |
| Engine run | `completed` | Done | success |
| Engine run | `failed` | Failed | destructive |
| Engine run | `cancelled` | Cancelled | neutral |
| Stage / graph node | `pending` | Not started | neutral |
| Stage / graph node | `active` | Running | info, pulsing dot |
| Stage / graph node | `completed` | Done | success |
| Stage / graph node | `skipped` | Skipped | neutral |
| Graph node | `failed` · `vetoed` | Failed · Stopped by a rule | destructive |
| Agent run | `queued` · `running` · `succeeded` · `failed` · `cancelled` | Queued · Running · Done · Failed · Cancelled | neutral · info · success · destructive · neutral |
| Gate | `pending` | Waiting for you (can act) · Waiting for approval | filled · neutral |
| Gate | `approved` · `rejected` · `cancelled` | Approved · Rejected · Cancelled | success · destructive · neutral |
| Build execution | `idle` · `running` · `paused` · `completed` | Not started · Running · Paused · Done | neutral · info · warning · success |
| Build execution | `blocked` (an escalation) | Waiting for you (can act) · Waiting for a decision | filled · neutral |

**Not changed by this table:** artefact states (Draft, Locked, Rejected, Superseded, Invalidated, Corrupted) and the lifecycle phase badges keep their words. "Locked" and "In review" from §4.31 map to Locked (neutral) and Waiting for you or Waiting for approval, by the same "can act" rule.

**Worked examples:**
- A Viewer opens a run that is `waiting_on_gate` → "Waiting for approval", neutral.
- The project's Owner opens the same run → "Waiting for you", filled, and Home lists it.
- A consumer app's run waiting on a gate, opened by the app owner, who decides it through the consumer API, not the UI → "Waiting for approval" (the UI offers no decision).

## 5. Data

One database and one `TevrinDbContext`. Keys are `Guid.CreateVersion7()`, times are UTC `timestamptz`, enums are strings. Each PR's schema change is one or more EF migrations.

| Entity (table) | Key fields | Uniqueness / constraints | Relationships | Notes |
| --- | --- | --- | --- | --- |
| Project (`projects`) | + `kind`, `description?`, `pack_id?` | `kind` not null, default `sdlc`; `pack_id` null for `sdlc`, set for `engine` and `app` | → packs | SDLC columns keep their NOT NULL constraints and take neutral defaults for other kinds, so `ProjectDto` stays unchanged for SDLC clients (FR-440). `pack_id` names the official, user or published pack the project runs (PR 2 decision) |
| EngineProjectMove (`engine_project_moves`) | `source_project_id`, `pack_id`, `engine_project_id`, `moved_at` | unique (`source_project_id`, `pack_id`) | → projects | FR-444 |
| Pack (`packs`) | `id`, `kind` (`user`, `official`), `slug?`, `title`, `project_id?`, `created_by`, `xmin` | `slug` unique (citext) when set; `project_id` unique when set | → projects (the authoring engine project) | official packs have no project |
| PackAgent (`pack_agents`) | `pack_id`, `key`, `title`, `description`, `prompt`, `prompt_version`, `model?`, `tools` (jsonb), `xmin` | unique (`pack_id`, `key`) | → packs (cascade) | |
| PackArtifactTemplate (`pack_artifact_templates`) | `pack_id`, `key`, `title`, `format`, `schema?` (jsonb), `skeleton?`, `approval`, `cascade`, `input`, `scope`, `xmin` | unique (`pack_id`, `key`) | → packs | |
| PackTool (`pack_tools`) | `pack_id`, `key`, `title`, `description`, `input_schema` (jsonb), `method`, `url`, `headers` (jsonb), `tier`, `xmin` | unique (`pack_id`, `key`) | → packs | |
| PackRule (`pack_rules`) | `pack_id`, `key`, `type` (`check`, `compute`, `fetch`), `title`, `definition` (jsonb), `examples` (jsonb), `xmin` | unique (`pack_id`, `key`) | → packs (cascade) | FR-513; added in PR 4 |
| PackSecret (`pack_secrets`) | `pack_id`, `name`, `description?`, `provided_by` (`publisher`, `either`, `consumer`), `value_encrypted?`, `last4?`, `updated_by`, `updated_at` | unique (`pack_id`, `name`) | → packs (cascade) | Data Protection, as other secrets. Values are never in snapshots or exports; `name`, `description` and `provided_by` are (FR-522) |
| PackFlow (`pack_flows`) | `pack_id`, `key`, `title`, `kind`, `config` (jsonb), `xmin` | unique (`pack_id`, `key`) | → packs | |
| PackPipeline (`pack_pipelines`) | `pack_id`, `key`, `title`, `mode` (`canvas`, `yaml`), `canvas?` (jsonb), `yaml?`, `xmin` | unique (`pack_id`, `key`) | → packs | |
| PackVersion (`pack_versions`) | `id`, `pack_id`, `state` (`draft`, `published`, `withdrawn`), `version?`, `content_hash`, `snapshot` (jsonb), `notes?`, `published_by?`, `published_at?`, `created_at` | unique (`pack_id`, `version`) when set; unique (`pack_id`, `content_hash`) for drafts | → packs (cascade, through the engine project's delete); a version pinned by another project's run blocks the delete (`pipeline_runs.pack_version_id` no action) | immutable after insert, except `state` |
| PipelineRun (`pipeline_runs`) | + `pack_version_id?` | | → pack_versions (no action: a pinned version can't be deleted on its own, but goes with its own project's runs) | null for official packs and SDLC |
| PackListing (`pack_listings`) | `pack_id` (PK), `visibility`, `status`, `summary`, `description`, `tags` (jsonb), `updated_at`, `xmin` | | → packs | |
| PackInvite (`pack_invites`) | `pack_id`, `email` (citext), `added_by`, `added_at` | unique (`pack_id`, `email`) | → packs (cascade) | |
| DeveloperApp (`developer_apps`) | `id`, `owner_user_id`, `name`, `description?`, `website_url?`, `client_id`, `status` (`active`, `disabled`), `llm_provider?`, `llm_model?`, `llm_credential_id?`, `created_at`, `last_used_at?` (the last token issued, to 5 minutes), `version` (the concurrency token; see D-1.0.0-59) | unique (`owner_user_id`, `name`); `client_id` unique | → users; → openiddict_applications by `client_id` | |
| InitialAccessToken (`initial_access_tokens`) | `id`, `user_id`, `token_hash`, `created_at`, `expires_at`, `used_at?` | `token_hash` unique | → users | FR-475 |
| AppPackAccess (`app_pack_access`) | `app_id`, `pack_id`, `state` (`active`, `removed`, `blocked`, `revoked`), `granted_at`, `changed_at`, `changed_by` | unique (`app_id`, `pack_id`) | → developer_apps (cascade), → packs | §4.109 |
| AppWorkspace (`app_workspaces`) | `id`, `app_id`, `pack_id`, `subject`, `project_id`, `created_at` | unique (`app_id`, `pack_id`, `subject`); `project_id` unique | → developer_apps, → packs, → projects | §4.112 |
| AppPackSecret (`app_pack_secrets`) | `app_id`, `pack_id`, `name`, `value_encrypted`, `last4`, `confirmed_hosts` (jsonb), `updated_at` | unique (`app_id`, `pack_id`, `name`) | → developer_apps (cascade), → packs | FR-523; deleted with the app, or when its owner removes the value |
| IdempotencyKey (`idempotency_keys`) | `app_id`, `key`, `request_hash`, `run_id`, `created_at` | unique (`app_id`, `key`) | → pipeline_runs | rows older than 24 h are deleted by the daily sweep |
| AppWebhook (`app_webhooks`) | `id`, `app_id`, `url`, `secret_encrypted`, `previous_secret_encrypted?`, `previous_secret_expires_at?`, `events` (jsonb), `paused`, `failure_streak`, `created_at` | ≤ 5 per app | → developer_apps (cascade) | |
| AppWebhookDelivery (`app_webhook_deliveries`) | `id`, `webhook_id`, `event_type`, `run_id?` (null for `ping`), `gate_id?`, `run_status?`, `stage?`, `status`, `attempts`, `next_attempt_at?`, `last_status_code?`, `last_error?`, `created_at`, `delivered_at?` | | → app_webhooks (cascade) | kept 30 days |
| OpenIddict (`openiddict_applications`, `_authorizations`, `_scopes`, `_tokens`) | OpenIddict's, with `Guid` keys | as OpenIddict's configuration | | FR-471 |
| ApprovalGate (`approval_gates`) | + `decided_by_actor?` (`app:<clientId>` for a gate decided through the consumer API), `decided_by_label?` (≤ 200, the app's `decidedBy`) | | | FR-494; null for decisions made in Tevrin |
| AppUser (`users`) | `email_confirmed` (exists) | | | FR-483 uses it |
| EmailVerificationLink (`email_verification_links`) | `id`, `user_id`, `token_hash`, `created_at`, `expires_at`, `used_at?` | `token_hash` unique | → users (cascade) | FR-483, D-1.0.0-61; the plain token is only in the email |
| PackInviteNotice (`pack_invite_notices`) | `pack_id`, `email` (citext), `sent_at` | unique (`pack_id`, `email`) | → packs (cascade) | FR-482, D-1.0.0-61: at most one invite notice per (pack, address), even after removal and re-adding |
| AuthDataProtectionKey (`auth_data_protection_keys`) | `id` (int), `friendly_name?`, `xml` | | | FR-534; read and written by `auth` only; `xml` protected by the encryption certificate outside Development and E2E |
| SignInTicket (`sign_in_tickets`) | `id`, `token_hash`, `purpose` (`sign_in`, `link`), `user_id`, `idp`, `provider_key?` (the Git-host account id, for `link`), `binding_hash`, `return_url`, `created_at`, `expires_at`, `used_at?`, `confirmed_at?`, `password_attempts` (link tickets; counted atomically) | `token_hash` unique | → users (cascade) | §4.125; written by `api`, redeemed by `auth`; pruned after a day |
| SignInProvider (`sign_in_providers`) | `key` (PK: `github`, `gitlab:<instanceId>`, `bitbucket`), `display_name`, `start_path`, `enabled`, `updated_at` | | | FR-532; written by `api`, read by `auth`; no secrets |

Retention: runs in app workspaces follow the same retention as other runs. Deleting an app or workspace deletes its projects and their runs. Audit events for app and pack actions are kept as other audit events.

## 6. API

Three contracts. `api` is same-origin behind the web server, and its contract and client are regenerated (rule 1). `consumer-api` has its own committed contract (FR-496). `auth` follows the OAuth and RFC 7591 wire formats, not ProblemDetails.

**`api` (browser session or PAT unless noted; additive)**

| Method | Route | Purpose | Errors | Auth |
| --- | --- | --- | --- | --- |
| GET | `/api/projects?kind=` | `kind` filter (FR-440). `ProjectSummaryDto.pendingGates` counts pending gates (engine: run gates; SDLC: release-version gates). `ProjectDto.movedTo` lists the engine projects an SDLC project's runs moved to (§4.102) that the caller can see. `PipelineGateInboxItemDto.projectKind` names the gate's project kind (FR-448) | | member |
| POST | `/api/engine-projects` | create (FR-441) | `VALIDATION → 400`, `NOT_FOUND → 404` (pack) | any user |
| GET | `/api/pipelines/{pipelineId}/definitions/{hash}/graph` | graph (FR-449) | `NOT_FOUND → 404` | Viewer |
| GET | `/api/packs?kind=official\|user` | packs with their pipelines `[{ id, slug, title, pipelines: [{ id, title }] }]` (FR-441, FR-451); `user` is empty until PR 3 | `VALIDATION → 400` | any user |
| GET, PATCH | `/api/engine-projects/{id}/pack` | the pack and its counts | `CONFLICT → 409` | Viewer / Contributor |
| GET, POST, PUT, DELETE | `/api/engine-projects/{id}/pack/{agents\|artifacts\|tools\|rules\|flows\|pipelines}[/{key}]` | component CRUD (FR-453–FR-459, FR-513) | `VALIDATION → 400`, `CONFLICT → 409`, `LIMIT_EXCEEDED → 409` | Viewer / Contributor |
| PUT, PATCH, DELETE | `…/pack/secrets/{name}` | set or remove a pack secret's value (FR-455); set its description and who provides it (FR-522) | `VALIDATION → 400`, `CONFLICT → 409` (a `base` secret can't be consumer-provided) | Owner, browser session |
| POST | `…/pack/tools/{key}/test` | test call (FR-457) | `TOOL_CALL_BLOCKED → 400`, `RATE_LIMITED → 429` | Contributor |
| POST | `…/pack/rules/{key}/test` | run a rule on sample documents (FR-514) | `VALIDATION → 400`, `TOOL_CALL_BLOCKED → 400`, `RATE_LIMITED → 429` | Contributor |
| GET | `/api/rules/catalogue` | check kinds and formula functions with their docs (FR-520) | | any user |
| POST | `…/pack/pipelines/{key}/validate` | diagnostics (FR-460) | | Viewer |
| POST, GET | `…/pack/import`, `…/pack/export` | zip in and out (FR-462) | `IMPORT_INVALID → 400`, `LIMIT_EXCEEDED → 409` | Contributor / Viewer |
| POST | `/api/projects/{id}/pipeline-runs` | unchanged; adds the kind rule and draft runs | `PROJECT_KIND_MISMATCH → 409`, `PACK_INVALID → 409` | Contributor |
| GET, POST | `…/pack/versions` | list, publish (FR-479) | `VERSION_INVALID → 400`, `VERSION_NOT_GREATER → 409`, `PACK_INVALID → 409`, `PACK_SLUG_TAKEN → 409`, `CONFLICT → 409` | Viewer / Owner |
| POST | `…/pack/versions/{version}/withdraw`, `…/pack/withdraw`, `…/pack/restore` | FR-481 | `CONFLICT → 409` | Owner (or admin) |
| GET, PUT | `…/pack/listing` | FR-480 | `VALIDATION → 400` | Viewer / Owner |
| GET, POST, DELETE | `…/pack/invites[/{email}]` | FR-482 | `LIMIT_EXCEEDED → 409` | Owner |
| GET | `…/pack/access` | apps with access and counts (FR-488) | | Owner |
| POST | `…/pack/access/{appId}/block`, `/unblock` | FR-487 | `NOT_FOUND → 404`, `CONFLICT → 409` (a transition §4.109 doesn't allow) | Owner |
| GET | `/api/marketplace`, `/api/marketplace/{slug}` | browse, detail (FR-485) | `NOT_FOUND → 404` | any user |
| GET, POST, PATCH, DELETE | `/api/apps[/{appId}]` | FR-472 | `VALIDATION → 400`, `CONFLICT → 409` (name), `LIMIT_EXCEEDED → 409` | owner |
| POST | `/api/apps/{appId}/secret`, `/disable`, `/enable` | FR-473 | | owner, browser session |
| POST | `/api/apps/initial-access-tokens` | FR-475 | `LIMIT_EXCEEDED → 409` | browser session |
| GET, POST, DELETE | `/api/apps/{appId}/access[/{slug}]` | FR-486, FR-487 | `VALIDATION → 400`, `NOT_FOUND → 404`, `ACCESS_BLOCKED → 403`, `PACK_NOT_LISTED → 409`, `LIMIT_EXCEEDED → 409`, `CONFLICT → 409` (a transition §4.109 doesn't allow) | owner |
| GET, PUT, DELETE | `/api/apps/{appId}/access/{slug}/secrets[/{name}]` | list the workflow's secrets with state and hosts; give, confirm or remove this app's value (FR-523) | `NOT_FOUND → 404`, `VALIDATION → 400` (the secret is `publisher`) | owner, browser session |
| GET, PUT | `/api/apps/{appId}/llm` | FR-497 | `CREDENTIAL_NOT_OWNER → 403` | owner |
| GET, POST, PATCH, DELETE | `/api/apps/{appId}/webhooks[/{id}]`, `/deliveries` | FR-498 | `VALIDATION → 400`, `LIMIT_EXCEEDED → 409` | owner |
| POST | `/api/apps/{appId}/webhooks/{id}/test`, `/rotate` | send a `ping` (D-1.0.0-64); rotate the signing secret with a 24-hour overlap (FR-498) | `/test`: `RATE_LIMITED → 429` (a ping from the last minute is still pending), `CONFLICT → 409` (the webhook is paused); both: `NOT_FOUND → 404` | owner, browser session for `/rotate` |
| GET, DELETE | `/api/apps/{appId}/runs`, `/api/apps/{appId}/workspaces[/{id}]` | FR-500, §4.112 | | owner |
| POST | `/api/auth/verify-email`, `/api/auth/verify-email/confirm` | FR-483: request 202, confirm 204 | `CONFLICT → 409` (already verified, or no SMTP), `RATE_LIMITED → 429`, `NOT_FOUND → 404` (unknown link), `LINK_EXPIRED → 410`, `LINK_USED → 410` | signed-in / anonymous link |
| POST | `/api/admin/users/{id}/verify-email` | an admin marks an email verified (FR-483) | `NOT_FOUND → 404` | admin, browser session |
| GET, POST | `/api/admin/official-packs`, `/api/admin/official-packs/{slug}/unlist`, `/list` | unlist an official pack on this instance (FR-484) | `NOT_FOUND → 404` | admin |
| GET | `/api/auth/signin?returnUrl=&prompt=` | 302 to `auth`'s authorize endpoint (FR-535) | | anonymous |
| GET | `/api/auth/oidc/callback` | 302 to `returnUrl`, or to `/login?error=SIGN_IN_FAILED` (FR-535) | | anonymous |
| POST | `/api/auth/logout` | **changed:** 200 `{ endSessionUrl }` instead of 204 (FR-536) | | signed-in |
| GET | `/api/auth/{github\|gitlab\|bitbucket}…` start routes | add `idpBinding` and `returnUrl` for sign-in through `auth`; end with a ticket (FR-537) | | anonymous |
| GET | `/api/auth/{host}/link/complete?ticket=` | save the pending connection of a confirmed link ticket (§4.125) | redirect to `/login?error=SIGN_IN_FAILED` | anonymous + external cookie |
| ~~POST~~ | ~~`/api/auth/login`~~, ~~`/api/auth/register`~~ | **removed** (FR-538, D-1.0.0-72) | 404 | |
| POST | `/api/testing/sign-in` | test seam (FR-539); mapped in `Testing`, or in Development with `Testing:SignInSeam=true` (CI's E2E job); `api` exits 1 if the flag is on anywhere else; not in `api.json` (D-1.0.0-86) | | anonymous |

Run pages for apps reuse `/api/pipeline-runs/{runId}/…`: the app's owner is the workspace's Owner.

**`auth`**

| Method | Route | Response | Errors |
| --- | --- | --- | --- |
| GET | `/.well-known/openid-configuration`, `/.well-known/jwks` | discovery, keys | |
| POST | `/connect/token` | 200 `{ access_token, token_type, expires_in, scope }` | `invalid_client → 401`, `invalid_scope → 400`, `unsupported_grant_type → 400`, `invalid_request → 400`, 429 |
| POST | `/connect/register` | 201 RFC 7591 client information | `invalid_token → 401`, `invalid_client_metadata → 400`, 429 |
| GET, POST | `/connect/authorize` | 302 with `code` (§4.123), `tevrin-web` only | `invalid_request`, `unauthorized_client`, `access_denied` (by redirect, or the Error page) |
| POST | `/connect/token` | adds `grant_type=authorization_code` for `tevrin-web`: `{ id_token, … }` | `invalid_grant → 400` |
| GET, POST | `/connect/endsession` | clears `tevrin.idp`; 302 to the registered post-logout URI, else Signed out (FR-536) | |
| GET, POST | `/account/signin`, `/account/register` | HTML pages (FR-532, FR-533) | form errors in the page; 429 |
| GET | `/account/external?ticket=`, `/account/signedout`, `/account/error` | §4.125, FR-536 | HTML |

**`consumer-api`** (Bearer access token; rules of §4.111)

| Method | Route | Response | Errors |
| --- | --- | --- | --- |
| GET | `/v1/workflows`, `/v1/workflows/{slug}` | FR-491 | `NOT_FOUND → 404` |
| POST | `/v1/workflows/{slug}/runs` | 201 run | `INPUT_INVALID → 400`, `VALIDATION → 400`, `PROVIDER_NOT_CONFIGURED → 409`, `SECRET_REQUIRED → 409`, `PACK_VERSION_UNAVAILABLE → 409`, `RUN_ALREADY_ACTIVE → 409`, `IDEMPOTENCY_CONFLICT → 409`, `QUOTA_EXCEEDED → 429`, `RATE_LIMITED → 429` |
| GET | `/v1/workflows/{slug}/runs`, `/v1/runs/{runId}`, `/stages`, `/timeline`, `/artifacts`, `/artifacts/{key}/versions/{version}`, `/outcomes`, `/gates` | FR-493 | `NOT_FOUND → 404` |
| POST | `/v1/runs/{runId}/gates/{gateId}/approve`, `/reject`, `/inputs/{artifactKey}`, `/cancel`, `/outcomes` | FR-494 | `GATE_NOT_PENDING → 409`, `INVALID_DECISION → 400`, `VARIANT_CHOICE_INVALID → 400`, `INPUT_INVALID → 400`, `RUN_NOT_ACTIVE → 409`, `OUTCOME_TARGET_MISSING → 409` |

Every `consumer-api` route can also answer `UNAUTHENTICATED → 401`, `APP_DISABLED → 403`, `INSUFFICIENT_SCOPE → 403`, `ACCESS_REVOKED → 403` and `RATE_LIMITED → 429`.

### Error codes

New codes. Existing ones keep their meaning.

| Code | Status | Meaning | User-facing copy |
| --- | --- | --- | --- |
| `PROJECT_KIND_MISMATCH` | 409 | The pipeline can't run on this kind of project | "This pipeline can't run in this project." |
| `LIMIT_EXCEEDED` | 409 | A count or size limit was reached; `detail` names it | "You've reached the limit of {limit}." |
| `IMPORT_INVALID` | 400 | The upload failed one or more checks; `problems[]` lists them | "The file couldn't be imported." (then the list) |
| `PACK_INVALID` | 409 | The pack has validation errors, so it can't run or be published | "Fix the pipeline's errors first." |
| `PACK_SLUG_TAKEN` | 409 | The slug is in use or reserved | "That name is taken. Choose another." |
| `PACK_NOT_LISTED` | 409 | The listing is unlisted, so new access isn't given | "This workflow isn't accepting new apps." |
| `PACK_VERSION_UNAVAILABLE` | 409 | The pack or version is withdrawn or doesn't exist | "That version isn't available." |
| `ACCESS_BLOCKED` | 403 | The publisher blocked this app | "The publisher has blocked this app." |
| `ACCESS_REVOKED` | 403 | The app's access to the workflow has ended | "This app no longer has access to the workflow." |
| `SECRET_REQUIRED` | 409 | The workflow needs a secret this app hasn't provided, or hasn't confirmed for the hosts this version sends it to; `secrets[]` names them | "This workflow needs your own credentials. Add them under Apps → Access." |
| `INSUFFICIENT_SCOPE` | 403 | The token lacks the workflow's scope | "The access token doesn't include this workflow's scope." |
| `APP_DISABLED` | 403 | The app is disabled or deleted | "This app is disabled." |
| `IDEMPOTENCY_CONFLICT` | 409 | The idempotency key was used with a different request | "This idempotency key was used for a different request." |
| `QUOTA_EXCEEDED` | 429 | A run or workspace quota was reached; `detail` names it | "The app has reached its {quota} limit. Try again later." |
| `TOOL_CALL_BLOCKED` | 400 / stage error | A tool call targeted an address that isn't allowed | "The tool tried to call an address that isn't allowed." |
| `FETCH_NOT_FOUND` | — (stage error) | A data source's request answered with a status listed as not found | "The data source didn't find what was asked for." |
| `FETCH_UNAVAILABLE` | — (stage error) | A data source timed out, failed after retries, was too large or wasn't JSON | "The data source couldn't be reached. Retry the stage." |
| `TOOL_RESPONSE_TOO_LARGE` | — (tool result) | The response was over 256 KB | "The tool's response was too large." |
| `SIGN_IN_FAILED` | — (redirect: `/login?error=`) | The OIDC callback or a link completion failed (FR-535) | "We couldn't sign you in. Try again." |

New definition diagnostics: `DEF_USER_PACK_CODE`, `DEF_USER_PACK_REFERENCE`, `DEF_USER_PACK_FIELD`, `DEF_USER_PACK_LIMIT`, `CANVAS_START`, `CANVAS_UNREACHABLE`, `CANVAS_CYCLE`, `CANVAS_DEAD_END`, `CANVAS_EDGE`, `CANVAS_INPUT`, and from PR 4 `FORMULA_SYNTAX`, `FORMULA_UNKNOWN_NAME`, `DEF_RULE_INPUT`, `RULE_EXAMPLE_FAILED`. The run-time formula errors `FORMULA_EVAL` and `FORMULA_LIMIT` appear in findings and as stage errors. The frontend maps all of them in `lib/errors` (rule 4). OAuth errors (`invalid_scope` and the rest) are protocol values, documented in `docs/reference/oauth.md`, and aren't `errorCode`s.

## 7. Pages and UI

| Route | Page | Content | States |
| --- | --- | --- | --- |
| `/build`, `/build/new`, `/build/[id]/…` | Build projects (was `/projects…`, FR-527, FR-528) | as today, without engine projects | as today |
| `/projects…` | redirect | 308 to `/build…` (§4.124) | |
| `/login`, `/register` | redirect pages (FR-538) | go to `/api/auth/signin`; `?error=SIGN_IN_FAILED` shows the error and **Try again** | error |
| `/engine` | Engine projects | list, search, filters, **New engine project** | loading · empty ("Create an engine project to build or run a pack") · error |
| `/engine/new` | New engine project | name, description; start blank, from an official pack, or from a pack file | validation · error |
| `/engine/[id]` | Overview | pack summary, publish state, latest runs, pending gates | loading · empty · forbidden (404) |
| `/engine/[id]/runs`, `/runs/[runId]`, `/runs/[runId]/replay` | Runs | run switcher, run graph, stage table, timeline, artefacts, outcomes, feedback, project artefacts; replay | loading · empty ("No runs yet. Start one") · error · read-only for Viewer |
| `/engine/[id]/agents[/key]`, `/templates[/key]` (artefact templates; `/artifacts` is Project artifacts), `/tools[/key]` (with the pack secrets panel), `/rules[/key]`, `/flows[/key]` | Builder pages | list + editor per component, usage, upload | loading · empty · validation · conflict (reload) · read-only |
| `/engine/[id]/pipelines`, `/pipelines/[key]` | Pipelines, canvas | FR-461; `yaml` mode shows text + graph | loading · invalid (diagnostics) · conflict · read-only |
| `/engine/[id]/triggers` | Triggers | schedules, webhooks (Owner) | as 0.8.0 |
| `/engine/[id]/publish` | Publish | versions, listing, invites, apps with access | not published yet · listed · unlisted · withdrawn |
| `/engine/[id]/settings/[section]` | Settings | general, members, llm, notifications, danger | as today |
| `/marketplace`, `/marketplace/[slug]` | Marketplace | browse; detail and **Use in an app** | loading · empty ("No workflows match") · not found |
| `/apps`, `/apps/new` | Apps | list; create, credentials shown once; initial access token (an initial access token isn't tied to an app, so a user with no apps can register one) | loading · empty ("Register an app to call workflows from your own software") · limit reached |
| `/apps/[appId]` | App | the app's name (editable here, D-1.0.0-68), credentials, endpoints, token request, rotate, disable, delete, initial access token | disabled banner |
| `/apps/[appId]/access` | Access | grants with state; remove; link to the marketplace; per workflow, its secrets: who provides each, the hosts it is sent to, set / not set / needs confirming, and a form to give or replace a value (FR-523) | empty · secrets needed (banner) |
| `/apps/[appId]/runs`, `/runs/[runId]` | App runs | FR-500 | loading · empty · error |
| `/apps/[appId]/webhooks`, `/settings` | Webhooks, settings | FR-498; Settings holds the LLM binding (FR-497), shown to the owner only (D-1.0.0-68) | validation · paused webhook |
| `/gates` | Gate inbox | all kinds, with links (FR-448) | as today |
| `/account` | Account | email verification state and action (FR-483) | SMTP not configured |
| `/projects/[id]/pipeline`, `/pipeline/replay` | removed | not-found page | |
| `/home` | Home (FR-566) | "Waiting for you" first, then as 0.6.0 | nothing waiting · loading · error |
| `/demo`, `/pricing` | Sample run, Pricing (marketing; FR-561, FR-562) | §3.12 | reduced motion |

Devices: desktop-first. Lists, run pages and the apps pages are usable at 360 px. The canvas editor needs 768 px or wider; below that it shows the outline and the read-only graph.

From PR 10 every app page follows §3.15: the §4.127 words, gate cards, the Why panel, the run header, `FailureCallout` and the FR-573 empty states.

Accessibility: WCAG 2.2 AA. The canvas has a full keyboard path (add, select, move, connect, delete, undo), visible focus, node and edge names for screen readers, an outline panel as a text equivalent, status shown by icon and text as well as colour, and no drag-only action (2.5.7). Secrets are shown once in a field with a copy button and an explicit "I've saved it" step. The 0.6.0 design system applies.

Frontend structure: `src/engine/canvas/` holds the generic graph and editor components (no imports from `src/features` or `src/app`, as the boundary rule says). New feature folders: `features/engine-projects`, `features/pack-builder` (with the Rules pages), `features/marketplace`, `features/apps`. New dependency: `@xyflow/react` (MIT), loaded only on pages that draw a graph, so the `/` first-load budget is unaffected. The browser still calls only same-origin `/api`: it never calls `auth` or `consumer-api`, and the CSP `connect-src 'self'` is unchanged.

### 7.1 Marketing site (PR 9)

**Hero copy** (D-1.0.0-93; Ben may change the words in review, as D-1.0.0-82 allows):
- Headline: "AI workflows you can watch, approve and ship."
- Second line (FR-555 two-tone): "Agents do the work. You decide at the gates."
- Subhead: "Tevrin Engine runs agents, tools and rules as pipelines you design on a canvas. Every run stops at your gates, keeps versioned artefacts, and can be called from your own apps. Free while in preview."

**Routes:** `/`, `/product`, `/product/engine`, `/product/packs`, `/product/marketplace`, `/product/developers`, `/product/build`, `/how-it-works`, `/integrations`, `/security`, `/faq`, `/changelog`, `/pricing` and `/demo`. `/self-host` is removed and redirects to `/`.

**Coverage.** Every feature appears in at least one anchored section. The section links to its docs page.

| Part | Feature | Page and anchor |
| --- | --- | --- |
| Engine | Engine projects (blank, from an official pack, from a file) | `/product/engine#projects` |
| Engine | Workflow builder: the canvas, agents, artefact templates (JSON or Markdown), communication flows, YAML mode, import and export | `/product/engine#builder` |
| Engine | HTTP tools, tiers, approvals and pack secrets | `/product/engine#tools` |
| Engine | Rules: checks, computations, data sources, formulas | `/product/engine#rules` |
| Engine | Runs: run graph, live status, artefacts, replay, prompt comparison, feedback | `/product/engine#runs` |
| Engine | Gates, approval modes, the gate inbox | `/product/engine#gates` |
| Engine | Schedules and signed webhooks | `/product/engine#triggers` |
| Packs | Impulse coaching, job applications, content studio, forecasting desk, market research desk | `/product/packs#<pack>` |
| Marketplace | Publishing versions, public and private listings, invites, withdraw, blocking apps | `/product/marketplace` |
| Developers | Developer apps, client credentials, registration, scopes, the consumer API, idempotency, subjects, webhooks, the LLM binding, consumer secrets | `/product/developers` |
| Build | The lifecycle (refinement to release), gates, versioned artefacts, rollback, guardian checks, review, releases | `/product/build#lifecycle` |
| Build | Git hosts, issue trackers, stacks, deployments and databases | `/product/build#integrations` |
| Platform | LLM providers (including the Fake and Ollama), notifications, connections, personal access tokens | `/product#platform` |
| Platform | Sign-in through Tevrin's identity provider, security and isolation | `/security` |
| Platform | What it costs, what you bring, the limits | `/pricing` |
| Engine | A sample run with a gate, no account | `/demo` |

### 7.2 Sign-in pages on `auth` (PR 8)

| Page | Content | States and copy |
| --- | --- | --- |
| `/account/signin` | Logo; "Sign in to Tevrin"; email, password; **Sign in**; "Continue with GitHub", "Continue with <GitLab instance name>", "Continue with Bitbucket" for each enabled host; "New to Tevrin? Create an account" | wrong credentials: "Email or password is incorrect."; locked: "Too many attempts. Try again in 5 minutes."; 429: "Too many requests. Wait a minute and try again." |
| `/account/register` | "Create your Tevrin account"; email, name, password (with the rule shown); **Create account**; "Already have an account? Sign in"; "Free while in preview." | email taken: "An account with this email already exists. Sign in instead."; password rule; validation per field |
| `/account/external` (link) | "Link <host> to your account"; the matched email; password; **Link and sign in** | wrong password: "That password isn't right."; after 3, the Error page |
| `/account/signedout` | "You've signed out of Tevrin." and a link to the web app | |
| `/account/error` | A plain sentence for each case (§4.125, an unknown client or redirect), and "Sign in again" | |

Every page has one `h1`, a skip link, labelled fields, errors tied to their fields (`aria-describedby`), visible focus, and contrast as the design system's. It has no third-party assets. From PR 9 the pages take the §7.3 look (FR-557).

### 7.3 Brand and tokens (PR 9)

Starting values. An agent may adjust a value to pass `tokens.test.ts`, and records the change in PROGRESS.md.

| Role | Light | Dark | Use |
| --- | --- | --- | --- |
| `--background` | warm off-white `#FAFAF9` | warm near-black `#0C0A09` | page |
| `--card`, `--popover` | `#FFFFFF` | `#161412` | surfaces, 1 px `--border` |
| `--foreground` (ink) | `#1C1917` | `#F5F5F4` | text, the mark |
| `--muted-foreground` | `#57534E` | `#A8A29E` | second heading line, secondary text |
| `--border` | `#E7E5E4` | `#292524` | dividers, cards |
| `--primary`, `--signal`, `--ring` | indigo `oklch(0.511 0.23 277)` | indigo `oklch(0.673 0.182 276.9)` | primary buttons, the signal segment, "Waiting for you", focus |
| `--success`, `--warning`, `--destructive` | as 0.6.0 | as 0.6.0 | status only |
| Charts | `--chart-1`…`--chart-5` as 0.6.0 | | data only |

**Type:** Geist Sans and Geist Mono (FR-555). **Radius:** `--radius` 0.5rem (from 0.75rem). **Motion:** `--duration-fast|base|slow` 150, 200 and 250 ms. **The product preview frame** on marketing pages always uses the dark values.

## 8. Non-functional requirements

- **Security, auth host:** client credentials only; secrets hashed (OpenIddict's PBKDF2); JWTs signed with RSA certificates held in configuration, never ephemeral outside Development and E2E; fixed issuer; forwarded headers trusted only from the platform edge; rate limits; no secret or token in logs; `Cache-Control: no-store`.
- **Security, web sign-in (PR 8):**
  - Passwords are typed only on `auth`.
  - The authorization code flow with PKCE `S256` uses a confidential client, exact redirect URIs, `state`, a nonce and single-use codes.
  - Tickets are hashed, single use, last 60 s and are bound to the browser.
  - The cookies `tevrin.auth` and `tevrin.idp` are HttpOnly, and Secure outside Development.
  - The `auth` pages have their own strict CSP and antiforgery.
  - The test seam can't run in Production.
  - No token, code or ticket is logged.
- **Security, consumer API:** local token validation plus a database grant check on every request; 404 for anything the app can't see; body and rate limits; no prompts, tool headers or secrets in any response.
- **Security, user packs:** no user code; YAML read with the safe reader; uploads bounded and path-checked; HTTP tools under §4.107 with a test for every row; tool output and all run inputs are untrusted and go to prompts in delimited data blocks; destructive tools always need an approval.
- **Isolation:** a publisher can't read consumer runs; a consumer can't read prompts or tool secrets; apps can't read each other's runs; subjects are separate projects. Each has an integration test that tries the forbidden read.
- **Secrets across parties:** a consumer's value is encrypted at rest, shown never, sent only to confirmed hosts over HTTPS, redacted from every record, and never readable by the publisher. A publisher's value is never used where the secret is `consumer`.
- **Privacy:** listings show the hosts a pack's tools call. Docs state that app run inputs go to the app owner's LLM provider and to those hosts. Invite emails are visible only to the pack's Owners.
- **Performance:** token issue p95 ≤ 150 ms and consumer API reads p95 ≤ 300 ms on preview with 50 concurrent clients; pack version load cached by hash; a 60-node canvas stays interactive (no frame over 100 ms on drag) and validates in ≤ 500 ms.
- **Reliability:** every host is stateless apart from the database. `auth` and `consumer-api` report not ready while migrations are pending. Only `api` runs migrations (pre-deploy), jobs and the Data Protection key ring.
- **Observability:** spans and logs tagged `tevrin.host`, `tevrin.app_id`, `tevrin.pack`, `tevrin.pack_version`; counters for tokens issued and refused (by reason), consumer requests by status and `errorCode`, tool calls by outcome, webhook deliveries by status; audit events for publish, withdraw, invite changes, access changes, app creation, secret rotation and tool secret changes.
- **Rules:** formulas are bounded by construction and by the §4.117 limits; data sources are read-only and under the §4.107 address rules; a rule's examples run on every validation; official packs' rules and compiled code are held to the parity rule (§4.121).
- **Determinism:** formula evaluation, every check kind, computations, compile, graph, snapshot hash, slug and key rules, visibility, the access state machine, the authorisation decision, HTTP tool URL building and address checks, and idempotency are pure functions with unit tests taken from §4.
- **Tests:** no real LLM or outbound HTTP (tools and webhooks are tested against an in-process fake server); integration tests start `auth` and `consumer-api` with `WebApplicationFactory` against the Testcontainers database; a Playwright spec per PR for the new pages, including an axe check of the canvas; the FR-439 guards in PR 1.
- **Performance, marketing (PR 9):**
  - The `/` first-load JS budget (200 KB gzipped) holds, and `/demo` has its own 250 KB.
  - The `h1` is server-rendered text and the Largest Contentful Paint element. The hero run is CSS only and starts after it paints.
  - Target: LCP under 2.5 s on a mid-range phone, checked by Ben on preview (Manual checks).
- **Accessibility, design (PR 9 and PR 10):**
  - WCAG AA text contrast and 3:1 non-text contrast in both themes.
  - Status is never shown by colour alone.
  - Every animation has a reduced-motion fallback.
  - Axe passes on every restyled page in both themes.
- **Compatibility:** `api`'s contract changes are additive except the removed Pipeline pages (frontend only). The consumer API is versioned by path (`/v1`).

### 8.1 OpenIddict (researched 2026-12-03)

| Topic | Finding | Consequence |
| --- | --- | --- |
| Version and licence | 7.10.0 is the latest stable (a security release), Apache-2.0, with .NET 10 builds. 8.0 is in preview and changes the schema | Use **7.10.x** (the newest patch). Stay on the current stable line. Move to 8.0 after it is stable, probably (D-1.0.0-46) |
| Dynamic client registration | Not built in, in 7.10 or the 8.0 previews (issue #2404 is open). The maintainer warns against open registration | Our own endpoint, always behind an initial access token (FR-474) |
| Scope permissions | Enforced by default at the token endpoint; a client needs `scp:<name>`. The stock error for a scope the client lacks is `invalid_request` | An event handler answers `invalid_scope` for both cases (FR-470) |
| Scale of scopes | Client permissions are one JSON column per client; no documented limit | ≤ 50 grants per app (FR-486). Scopes aren't listed in `scopes_supported` |
| Token format | JWT, encrypted by default. Local validation by a separate API needs signed, unencrypted access tokens or a shared key | `DisableAccessTokenEncryption()`; validation from JWKS (FR-469, FR-489) |
| Revocation | Locally validated tokens live until expiry | 30-minute tokens plus the per-request grant check (FR-490) |
| Keys | Development and ephemeral keys aren't for production; register several certificates to rotate | Certificates from configuration; fail to start without them (FR-469) |
| Store | EF Core entities set their own table names, so the snake_case convention may not rename tables | Table names set explicitly, and the migration SQL reviewed (FR-471) |
| Pruning | The Quartz integration is removed in 8.0 | A hosted service calling `PruneAsync` (FR-471) |
| Proxies | HTTPS is required; behind a TLS-terminating edge the host must honour forwarded headers and set the issuer | `Tevrin.Hosting` forwarded headers; `Auth:Issuer` required (FR-468) |

### 8.2 Formula engine (researched 2026-12-03)

No .NET library gives bounded evaluation, decimal arithmetic, maturity and a permissive licence together, so Tevrin implements the language itself (D-1.0.0-34).

| Candidate | Why not |
| --- | --- |
| CEL (`Celly` 1.2.1, Apache-2.0) | The right language, bounded by design. But there is no official .NET implementation; this one is under five months old with one maintainer, numbers are doubles, and it has an iteration limit only |
| JSONata (`Jsonata.Net.Native` 3.0.0, MIT) | Decimal arithmetic, but the evaluator has a depth limit only: no step limit, time limit or cancellation |
| JavaScript (`Jint` 4.18.2, BSD-2) | Every limit is there, but it is a full language in-process (user code, D-1.0.0-1), numbers are doubles, and its own threat model says it isn't a security boundary |
| NCalc 7.6.0 (MIT) | Decimal mode, but no JSON access, lists or macros |
| JsonLogic (json-everything) | MIT only up to 5.5.0; later versions carry a fee agreement. Rules are JSON trees, not formulas |

The language borrows CEL's syntax and macros because they are familiar. There is no plan to adopt a CEL library: Tevrin's language is extended when it needs more (D-1.0.0-50).

## 9. Architecture and environments

### 9.1 Runtime architecture (target)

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
  B -->|"sign in (OIDC pages, PR 8)"| AU
  W -->|"/api + WebSocket"| A
  A -.->|"code exchange, discovery, keys (PR 8)"| AU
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

- `api` stays private and is the only host with the volume, the job workers and the migration bundle.
- `auth` and `consumer-api` are public, stateless, and share the database. They never call `api`. From PR 8, `api` calls `auth` as an OIDC client: discovery, keys and the code exchange, over `auth`'s public https URL as `consumer-api` does (D-1.0.0-63). `auth` keeps its session key ring in the database (FR-534).
- All three run from **one backend image**; `TEVRIN_HOST` picks the entry assembly.

### 9.2 Assemblies (target)

```mermaid
flowchart TB
  subgraph hosts [Hosts]
    API[Tevrin.Api]
    AUTH[Tevrin.Auth]
    CON[Tevrin.ConsumerApi]
  end
  HOSTING[Tevrin.Hosting]
  PLAT["Tevrin.Platform<br/>packs · marketplace · apps · access services"]
  PLATD["Tevrin.Platform.Domain<br/>pure rules of §4.103–§4.115"]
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

Rules kept: no `Tevrin.Engine.*` assembly references a product project or a pack; no pack references another pack or a product project. Rules added: FR-502. `Tevrin.Auth` reaches the engine only through `Tevrin.Platform`'s registration and access services, and uses none of its run code. The canvas compiler, definition graph, HTTP tool rules, the formula language, the function catalogue and the check kinds are generic, so they live in `Tevrin.Engine.Domain`; the rule, computation and data source runners live in `Tevrin.Engine.Runtime`; the HTTP tool executor and the dynamic pack source live in `Tevrin.Engine.Runtime` behind an interface that `Tevrin.Platform` implements.

### 9.3 Onboarding and a run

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

### 9.4 What the survey found (basis for §3.1 and for later work)

| Finding | Evidence | Action |
| --- | --- | --- |
| One host composes everything | `Tevrin.Api/Program.cs` registers 37 endpoint groups and all workers; Tevrin.Api is 51k lines | FR-431, FR-432, new hosts |
| Pack boilerplate repeated five times | each pack has its own `Open`/`ReadText`, registration loops and `*InputsSource`; five registration files in `Tevrin.Api/Pipelines` | FR-433 |
| Error codes declared twice | all 34 engine codes repeated in `ErrorCodes.cs` | FR-434 |
| Very large files | nine files over 1,000 lines (§3.1 FR-436) | FR-436, §4.116 |
| Duplicated frontend helpers | formatters in `engine/format.ts` and `features/projects/labels.ts`; two `prettyJson` | FR-435, FR-437 |
| Duplicated deploy jobs | two ~230-line jobs in `deploy.yml` | FR-438 |
| Dead leftovers | empty test folders from before the rename; porting notes in `navigation.ts` | FR-435 |
| Migrations are 143k of Infrastructure's 172k lines | 37 migrations with Designer files | **Not in 1.0.0** (D-1.0.0-7). Candidate: a 1.x baseline squash (Q7) |
| The SDLC keeps two state stores and duplicate gate and run routes | `PipelineRunSyncInterceptor`, `SdlcMachine`, `/api/projects/{id}/gates`, 30 files in `Tevrin.Api/Agents` | **Not in 1.0.0**. Candidate for its own release (Q7) |
| Git host UI and API repeated three times | `features/github`, `gitlab`, `bitbucket` and their admin, connection and wizard parts | Not in 1.0.0. Candidate (Q7) |
| Persistence sits in a project with Git and LLM code | hosts that need only the database reference all of `Tevrin.Infrastructure` | 1.0.0 limits use by namespace (FR-502). Moving the context out would mean moving migrations (rule 5), so it waits (Q7) |

### 9.5 Environments

| | Local dev loop | Docker Desktop Kubernetes | Railway `preview` | Railway `production` |
| --- | --- | --- | --- | --- |
| `web` | :3000 | localhost:8080 | `tevrin.benfielder.com` (was `aide.benfielder.com`) | `www.tevrin.dev` |
| `api` | :5080 | private | private | private |
| `auth` | :5081 | localhost:8081 | `auth.tevrin.benfielder.com` | `auth.tevrin.dev` |
| `consumer-api` | :5082 | localhost:8082 | `api.tevrin.benfielder.com` | `api.tevrin.dev` |

- **New configuration:** `Auth__Issuer`, `Auth__ConsumerAudience`, `Auth__SigningCertificates__0__Pfx` and `__Password`, `Auth__EncryptionCertificates__0__…`, `Consumer__Limits__*`, `Tools__Http__AllowPrivateNetworks`, `Tools__Http__DeniedHosts`. `App__PublicBaseUrl` gains siblings `App__AuthBaseUrl` and `App__ConsumerBaseUrl`, which the UI shows in snippets. Secrets are never committed (rule 6); the certificates are operator-set Railway variables on `auth` only.
- **Certificates:** Ben creates two RSA certificates per environment before PR 5 deploys (Q2). He does this when asked: the agent building M99 stops and tells Ben when the `auth` service is ready to deploy and needs them, and doesn't deploy `auth` before he confirms. The operations page gives the commands and the rotation steps.
- **DNS:** the custom domains above (D-1.0.0-43, D-1.0.0-55), added by hand as today, then recorded in `deploy/railway/README.md`. `Auth__Issuer` is `https://auth.tevrin.benfielder.com/` on preview and `https://auth.tevrin.dev/` on production, and `Auth__ConsumerAudience` is the matching `https://api.…/`.
- **Preview web domain move (D-1.0.0-55):** preview `web` moves from `aide.benfielder.com` to `tevrin.benfielder.com`. Ben adds the custom domain on `web` and its DNS record. Then `App__PublicBaseUrl` on `api` (preview), `RAILWAY_WEB_URL` in the `preview` GitHub environment, and the preview GitHub App's homepage and callback URLs change to `https://tevrin.benfielder.com`. Once the smoke test passes on the new domain, the old domain is removed. The repo's docs, IaC comments and variable inventory name the new domain.
- **Web sign-in (PR 8):**
  - `auth` is required wherever `web` runs (FR-540).
  - New variables: `Auth__WebClient__ClientSecret` on `api` and `auth`; `Auth__WebClient__RedirectUris__0` and `Auth__WebClient__PostLogoutRedirectUris__0` on `auth`; `Auth__Issuer` and `Auth__MetadataAddress` on `api`.
  - Redirect URIs per environment: `http://localhost:3000/api/auth/oidc/callback` (dev loop), `http://localhost:8080/…` (Kubernetes), `https://tevrin.benfielder.com/…` (preview) and `https://www.tevrin.dev/…` (production).
  - The Git-host OAuth apps keep their callback URLs, because those flows still finish on the web domain (FR-537).
  - Before PR 8 merges, `auth` must be live on preview (`AUTH_ENABLED=true`, certificates set). Every user signs in once more after the deploy.
- **Railway IaC:** `.railway/railway.ts` adds the `auth` and `consumer-api` services (same image build as `api`, different `TEVRIN_HOST`, no volume, no pre-deploy command). Plan size and cost are Ben's call (Q8).
- **Email:** only FR-483's verification link and the optional invite notice use SMTP. Without SMTP, private packs still work for accounts verified through a Git host or by an admin.
- **Seed data (Development and E2E):** one engine project with a sample user pack (two agents, a gate, one `GET` tool against the in-process fake), one published listing, and one app with access.
- **Agents' autonomy** is unchanged: `preview` only, and production when Ben asks.

## 10. Decisions and assumptions

| ID | Decision | By | Status |
| --- | --- | --- | --- |
| D-1.0.0-1 | A tool in a user pack is a declared HTTPS request. No user code and no MCP servers in 1.0.0 | Ben (interview) | agreed |
| D-1.0.0-2 | The IdP serves developer apps only, with client credentials. The web app keeps cookie sign-in | Ben (interview) | superseded by D-1.0.0-71 (2026-12-10) |
| D-1.0.0-3 | App runs use the app owner's LLM keys | Ben (interview) | agreed |
| D-1.0.0-4 | Access is granted automatically when the listing is visible to the app's owner. Publishers can block | Ben (interview) | agreed |
| D-1.0.0-5 | App gates are decided through the consumer API and in Tevrin by the app's owner | Ben (interview) | agreed |
| D-1.0.0-6 | The five compiled packs become official marketplace packs, and existing non-SDLC runs move to engine projects | Ben (interview) | agreed |
| D-1.0.0-7 | Refactoring is targeted and behaviour-preserving. No migration squash, no SDLC slimming | Ben (interview) | agreed |
| D-1.0.0-8 | Any user may create engine projects and apps. Engine projects reuse project roles. An app has one owner | Ben (interview) | agreed |
| D-1.0.0-9 | The version is **1.0.0**: the engine becomes a product with a public API and a stable `/v1` contract, and the Pipeline tab's removal is a breaking change | Claude (Ben suggested it) | assumed |
| D-1.0.0-10 | "Communication flows" are named, reusable multi-agent arrangements (conversation, debate, ensemble, map, variants) that compile to the 0.8.0 constructs. This also gives the unused `conversation` and `map` constructs their first users | Claude | assumed |
| D-1.0.0-11 | "Artefact templates" are artefact definitions: key, format, JSON Schema or Markdown skeleton, approval and scope | Claude | assumed |
| D-1.0.0-12 | An engine project holds exactly one pack. Several pipelines live in that pack | Claude | assumed |
| D-1.0.0-13 | App runs live in hidden `app` projects, one per (app, pack, subject). The engine's project scoping then isolates subjects with no engine query changes, and `PipelineRun.ProjectId` stays required | Claude | assumed |
| D-1.0.0-14 | One scope per pack (`pack:<slug>`), not per version or pipeline. The consumer API also checks the grant in the database on each request, so revocation is immediate | Claude | assumed |
| D-1.0.0-15 | Dynamic client registration always needs an initial access token tied to a signed-in user. Open registration is refused (OpenIddict's maintainer calls it a security risk). RFC 7592 is out | Claude | assumed |
| D-1.0.0-16 | Job workers stay in `api`. `consumer-api` only enqueues. Live updates cross hosts by PostgreSQL `NOTIFY` | Claude | assumed |
| D-1.0.0-17 | One database, one `TevrinDbContext` and one migration bundle for all hosts, including the OpenIddict tables | Claude | assumed |
| D-1.0.0-18 | One backend image for the three hosts, selected by `TEVRIN_HOST` | Claude | assumed |
| D-1.0.0-19 | OpenIddict 7.10.x, signed unencrypted JWT access tokens of 30 minutes, validated locally | Claude | assumed |
| D-1.0.0-20 | The token endpoint answers `invalid_scope` for unknown and unpermitted scopes alike | Claude | assumed |
| D-1.0.0-21 | A pack's secrets belong to the pack. Superseded in part by D-1.0.0-47: the publisher chooses per secret who provides the value for consumers' runs. The listing discloses the hosts each secret is sent to | Claude, then Ben | agreed |
| D-1.0.0-22 | Private invites match **verified** emails only, so email verification is added (FR-483) | Claude | assumed |
| D-1.0.0-23 | The canvas compiles on the server. A pipeline the canvas can't express is edited as YAML. No YAML or code-editor library is added to the frontend | Claude | assumed |
| D-1.0.0-24 | Graphs use `@xyflow/react`. It is the only new frontend dependency | Claude | assumed |
| D-1.0.0-25 | Consumer routes are `/v1/*` on their own host, and auth routes follow the OAuth conventions. The `/api` prefix rule now applies to `api` only | Claude | assumed |
| D-1.0.0-26 | Marketplace packs can't be installed into engine projects in 1.0.0; apps consume them | Claude; confirmed by Ben (D-1.0.0-44) | agreed |
| D-1.0.0-27 | Rotating a client secret replaces it at once, with no overlap, because OpenIddict stores one secret per client | Claude | assumed |
| D-1.0.0-28 | The limits in §4.103, §4.105, §4.107 and §4.113 are starting values held in options. Ben accepted them and may review them later | Claude; confirmed by Ben | agreed |
| D-1.0.0-29 | 1.0.0 ships as six build PRs and a release PR (§12). Each build PR leaves `main` deployable. Amended by D-1.0.0-70: nine build PRs, and by D-1.0.0-88: ten | Ben asked for several PRs; split by Claude | assumed |
| D-1.0.0-30 | The official packs are converted in a hybrid way: what fits becomes rules, the rest stays compiled. Users get the same rule parts | Ben (interview 3) | agreed |
| D-1.0.0-31 | Users author rules from a catalogue of check kinds, plus formulas for scores, thresholds and derived artefacts | Ben (interview 3) | agreed |
| D-1.0.0-32 | Market data, and any other outside data, can be declared as a data source stage. It replaces the compiled adapters where parity holds | Ben (interview 3) | agreed |
| D-1.0.0-33 | Rules are their own PR, after the pack builder | Ben (interview 3) | agreed |
| D-1.0.0-34 | The formula language is Tevrin's own small, bounded, decimal evaluator in `Tevrin.Engine.Domain`, with CEL-style syntax. No library is added | Ben (interview 3) | agreed |
| D-1.0.0-35 | Checks, computations and data sources are one component kind, the **rule**, with a `type`. That gives one page, one alias mechanism and one place for inputs | Claude | assumed |
| D-1.0.0-36 | The parity rule (§4.121) decides each conversion: existing assertions must pass unchanged, otherwise the item stays compiled. The Convert, Try and Stay split is the plan, and PROGRESS.md records the result | Claude | assumed |
| D-1.0.0-37 | Converted names are aliased so runs pinned to 0.9.0 definitions finish, including follow-ups due up to 400 days later. The aliases have no removal date | Claude | assumed |
| D-1.0.0-38 | The coach load rules and the two Markdown renders stay compiled. No template language is added in 1.0.0 (D-1.0.0-49) | Claude; confirmed by Ben | agreed |
| D-1.0.0-39 | Data sources are `GET` only and need no approval. Writing stays with agents' tools, under tiers and approvals | Claude | assumed |
| D-1.0.0-40 | Secrets are per pack, shared by tools and data sources. Official packs take theirs from instance configuration under the existing variable names | Claude | assumed |
| D-1.0.0-41 | Functions are frozen once released: new behaviour means a new name, so a published pack version never changes meaning | Claude | assumed |
| D-1.0.0-42 | A rule's examples must pass before a pack runs or is published, and are not part of the content hash | Claude | assumed |
| D-1.0.0-43 | Public domains: preview `auth.tevrin.benfielder.com` and `api.tevrin.benfielder.com` (amended 2026-12-04, were `auth.benfielder.com` and `api.benfielder.com`); production `auth.tevrin.dev` and `api.tevrin.dev` (was Q1) | Ben (answers) | agreed |
| D-1.0.0-44 | Installing another user's marketplace pack into an engine project is not in 1.0.0, and may come later (was Q3) | Ben (answers) | agreed |
| D-1.0.0-45 | RFC 7592 client management, `private_key_jwt` and "Sign in with Tevrin" are likely for 1.1.0, not 1.0.0 (was Q5) | Ben (answers) | agreed |
| D-1.0.0-46 | OpenIddict stays on the current stable line (7.10.x). A move to 8.0 is probable once it is stable (was Q6) | Ben (answers) | agreed |
| D-1.0.0-47 | Consumers can supply their own values for a pack's secrets. The publisher sets each secret to `publisher`, `either` or `consumer`; with `consumer`, the publisher's value is never used for a consumer's run, so the publisher bears no cost for it (was Q4; §3.9) | Ben (answers) | agreed |
| D-1.0.0-48 | Both Railway environments have run the start-up backfills for 0.1.0 and 0.6.1 data, so FR-435 removes them (was Q10) | Ben (answers) | agreed |
| D-1.0.0-49 | A template language for rendering documents is looked at for the next version (was Q13) | Ben (answers) | agreed |
| D-1.0.0-50 | No CEL library later: Tevrin's formula language is built up when it needs more (was Q14) | Ben (answers) | agreed |
| D-1.0.0-51 | A desk's market data adapter is deleted in 1.0.0 once all its items pass parity (was Q15) | Ben (answers) | agreed |
| D-1.0.0-52 | A consumer's secret value is sent only to the hosts its owner saw and confirmed when setting it. A version that sends it elsewhere needs a new confirmation before it runs for that app (§4.122) | Claude | assumed |
| D-1.0.0-53 | Consumer secret values are set only in Tevrin, in a browser session, never through the consumer API: only `api` holds the encryption keys | Claude | assumed |
| D-1.0.0-54 | A secret `base` URL is allowed only in official packs (amended 2026-12-05); it stays `publisher`, so a consumer can't redirect a pack's requests. Official packs' secrets stay `publisher` in 1.0.0 | Claude | assumed |
| D-1.0.0-55 | Preview `web` moves from `aide.benfielder.com` to `tevrin.benfielder.com`, so preview's three domains sit under `tevrin.benfielder.com` (2026-12-04). Done with M99's DNS work, by the §9.5 steps; Ben may move it earlier by hand | Ben | agreed |
| D-1.0.0-56 | A rule's definition is stored as `jsonb` and snapshotted with sorted keys, which loses mapping order. So a `compute` rule's `let` and `output.value`, whose order matters (§4.120), are stored as ordered lists of `{ name, formula }` on every write (API, import and the official-pack loader), and export writes them back as YAML mappings in declared order. Check rules are unaffected (2026-12-05, M94 review) | Claude | assumed |
| D-1.0.0-57 | FR-513's canvas inspector picker for check rules (validation, requirements, veto) ships in M95 with the canvas's compute and data source nodes, because the canvas document needs rule references in the backend model first. Until then an agent node lists the pack's check rules read-only, each linked to its page, and pipelines name rules in YAML mode (2026-12-05, M94 review) | Claude | assumed |
| D-1.0.0-58 | Parity is judged on every input a real run can produce, not only on the existing tests: a rule that matches every test but gives a different finding, order, artefact byte or limit failure on a schema-valid input stays compiled. This applies to **Convert** rows too, so FR-518's "no class implements its old name" holds only for the items that converted; PROGRESS.md records, for each item that stayed, the tests that would fail or the real input that differs. In 1.0.0 the Convert rows kept compiled this way are careers' fit-evidence, studio's research-grounding, script-traceability and package-rules, forecasting's news-grounding and markets' risk-limits (2026-12-06, M96–M97 reviews) | Claude | assumed |
| D-1.0.0-59 | Developer apps, as built in M100: the 5-token limit counts unused, unexpired initial access tokens (a used one no longer counts); a registration past the 20-app limit or with a duplicate name gets 400 `invalid_client_metadata` and leaves its token unused; an app records `last_used_at` for the Apps list's "last use", and a token its `created_at`. Writing `last_used_at` must not make an owner's edit fail, so `developer_apps` uses an integer `version` column as its concurrency token instead of `xmin` (the CLAUDE.md convention): it goes up on edit, disable and enable, not on last use. Deleting an app needs no version. Disabling an app asks for confirmation and enabling doesn't (2026-12-06, M100 review) | Claude | assumed |
| D-1.0.0-60 | A published snapshot keeps each pipeline id as `<key>`, the same as the draft, so its content hash equals the draft's and publishing an unchanged draft is caught (409 `CONFLICT`, FR-479). The public name `<slug>.<key>` is derived from the pack's slug wherever a published pipeline is addressed (the listing, `/api/marketplace`, the consumer API, M103). The snapshot carries `secrets: [{ name, description, providedBy }]` only when the pack declares secrets, so earlier hashes don't change (FR-522). Amends §4.105 row 3 | assumed (Claude, M101a) |
| D-1.0.0-61 | Invites and email verification, as built in M101b. The verification link is `/verify-email#token=…`: the token is in the fragment, so it never reaches a server log; it is stored hashed (`email_verification_links`), single use, made inside the background email job, and a new link expires the account's earlier unused ones; at most `Auth:EmailVerification:MaxPerDay` (5) a day, then 429 `RATE_LIMITED`. An invite notice is sent once per (pack, address) ever, and only once the pack is published (the link needs its slug); addresses invited earlier get none. `POST /api/auth/verify-email` gives 409 `CONFLICT` when already verified or SMTP isn't configured (`AuthProvidersDto.emailVerification` tells the UI). Invite audit events have no project, so only Owners see invited addresses. A user pack with no published version isn't in the marketplace; an official pack's detail lists no hosts (it reaches market data through host adapters). An account can't become unverified, so §4.109's "owner loses verification" row can't happen yet | assumed (Claude, M101b) |
| D-1.0.0-62 | Access, as built in M102. An app uses a grant only while its owner can see the listing (§4.108). Withdrawing the pack, making the listing private or removing an invite revokes (state `revoked`, permission removed) the grants of owners who lose sight of it. Other ways of losing sight (leaving the engine project, losing the admin role) don't change the grant's state, but the consumer API checks visibility on every request and answers 403 `ACCESS_REVOKED`. An access request checks, in order: not visible → 404, blocked → 403 `ACCESS_BLOCKED`, already active → 200 (even when unlisted), unlisted → 409 `PACK_NOT_LISTED`, over 50 → 409 `LIMIT_EXCEEDED`. A repeated remove or block is a no-op; a transition §4.109 doesn't allow is 409 `CONFLICT`; unblock leaves the grant `removed`. The publisher's view lists grants in every state. A consumer secret value is at least 8 characters; it can be managed while the owner can see the listing, whatever the grant's state, so removing access keeps it; `confirmHosts` must equal the hosts the latest published version sends it to | assumed (Claude, M102) |
| D-1.0.0-63 | The consumer host, as wired in M103. `consumer-api` reads the auth host's discovery document and keys from `Auth:MetadataAddress`, which defaults to the issuer's public https URL. On the local cluster it uses the private address (`http://auth:8081`, allowed there by `Auth:AllowHttpMetadata`); on Railway it uses public https, because `auth` accepts http only on loopback. The Railway service is declared and deployed only when the GitHub environment variable `CONSUMER_ENABLED` is `true`, as `auth` is with `AUTH_ENABLED` (M99), so merging before the service exists is safe. The deploy smoke always checks health and the 401 challenge; FR-501's quick-start (token, list, start a run, read it) runs on preview only when its client credentials are set, because each run spends the app owner's LLM keys. Amends FR-489 ("over the private network where there is one") and FR-501 | assumed (Claude, M103) |
| D-1.0.0-64 | App webhooks, where FR-498 and §4.114 are silent. `POST /api/apps/{appId}/webhooks/{id}/test` sends a `ping` event (`{id, type, createdAt, app}`; no run). A ping made within the last minute that hasn't finished refuses another with 429 `RATE_LIMITED`; an older ping still waiting to retry is superseded (it fails, "Superseded by a newer test delivery"); so a lost or slow ping never blocks testing for long. A paused webhook refuses a test with 409 `CONFLICT`. During the 24 h rotation overlap each request carries two `v1=` signatures, one per secret. Every non-2xx answer, timeout or blocked address is a failed attempt; a delivery whose run or webhook was deleted, or whose webhook is paused, fails at once. After 20 failed attempts in a row the webhook pauses, its owner is emailed and an `APP_WEBHOOK_CHANGED` audit event is recorded. Creating a webhook and rotating its secret need a browser session (a personal access token gets 403), because the answer shows the secret. Deliveries are recorded in the same transaction as the run or gate change and sent by `api` only, off the sweeper's loop | assumed (Claude, M104) |
| D-1.0.0-65 | Publishing, as built in M101a. A first publish creates the listing `private` and `listed`; `PUT …/pack/listing` also works before the first publish; `status: withdrawn` through PUT is 400 `VALIDATION`; withdrawing a pack that was never published is 409 `CONFLICT`; restoring sets the listing to `unlisted`. A new version must be greater than every published and withdrawn version, while the unchanged-content check compares with the latest published one. A slug whose `pack:<slug>` scope exists is `PACK_SLUG_TAKEN`. A used secret with no value blocks publishing unless it is `consumer`. Deleting an engine project whose listing is `listed` or `unlisted` is 409 `CONFLICT`. Official packs: the start-up sync takes an advisory lock and inserts each official pack's row, public `listed` listing and `pack:<id>` scope; its version is the product version, read at request time (no `pack_versions` rows); admins unlist and list through `GET /api/admin/official-packs` and `POST …/{slug}/unlist`, `/list`. Withdraw calls an access-revocation seam that M102 fills | assumed (Claude, M101a) |
| D-1.0.0-66 | Invites and marketplace, further M101b detail. `POST …/pack/invites` takes `{ emails: [] }` and returns the list; addresses are stored trimmed as typed and compared case-insensitively (§4.108). Confirming a verification link is anonymous and answers 204, 404 for an unknown link, 410 `LINK_USED` or `LINK_EXPIRED` (approval links keep `LINK_USED` as 409). Admins verify an email through `POST /api/admin/users/{id}/verify-email`. Marketplace browse narrows candidates in SQL and decides visibility with the one §4.108 function. New settings: `Auth:RateLimits:MarketplaceSearchPerMinute` (120), `VerifyEmailPerMinute` (3) and `VerifyEmailConfirmPerMinute` (10, per IP) | assumed (Claude, M101b) |
| D-1.0.0-67 | Consumer host challenges and settings, as built in M103a and M103c. A request with no token gets a bare `WWW-Authenticate: Bearer`; an invalid token and `APP_DISABLED` get `error="invalid_token"`; `INSUFFICIENT_SCOPE` and `ACCESS_REVOKED` get `error="insufficient_scope", scope="pack:<slug>"`. Unauthenticated `/v1` calls are rate-limited per IP. A body over 1 MB is 413, mapped to `VALIDATION`. An unknown or unpublished `?version=` is 404. Discovery reports each secret's `state` beside `set`. Responses are `Cache-Control: no-store`. The host is ready when the database is reachable and the official definitions have loaded. Settings: `Auth:MetadataAddress`, `Auth:AllowHttpMetadata` and `Consumer:Limits:RequestsPerMinute` (120) | assumed (Claude, M103) |
| D-1.0.0-68 | The app's name stays editable on the app overview (`/apps/{appId}`), not on Settings as §7 first listed. Settings holds the LLM binding, and its section and link show to the owner only: admins can read the overview, but `/llm` is owner-only (M103d) | assumed (Claude, M103) |
| D-1.0.0-69 | The end-to-end proof for FR-501 and FR-503. `IntegrationGuideFlowTests` runs the integration guide's requests in order against the real `api`, `auth` and `consumer-api` hosts in-process on PostgreSQL (register an app in the UI and with `/connect/register`, request access, a client-credentials token, list and describe, start with `Idempotency-Key` and replay, poll, a signed webhook verified independently, a gate approved with `decidedBy`, artefacts, and the guide's reachable errors). It stands in for a Playwright spec, which would need the auth and consumer hosts in the E2E job. Errors with their own tests (`RATE_LIMITED`, `QUOTA_EXCEEDED`, `SECRET_REQUIRED`) aren't repeated there. The deployed path is covered by `smoke-consumer.sh` (health, the 401 challenge, and on preview the opt-in quick start, D-1.0.0-63). The sample app (FR-507) is syntax-checked in CI and run by hand (Manual checks). Amends FR-501's "E2E spec" and FR-503's "every request is run by the FR-501 smoke test or E2E spec" | assumed (Claude, M105) |
| D-1.0.0-70 | Ben's additions of 2026-12-10 join 1.0.0 before the release: the Markdown input fix, Build projects, web sign-in through the IdP, the marketing site and the docs. They ship as PR 7 to PR 9 (§12), so 1.0.0 has nine build PRs and the release PR | Ben; split by Claude | agreed |
| D-1.0.0-71 | Tevrin web signs in through the IdP as an OIDC client. The sign-in pages are served by `auth`. `api` is the confidential client (code + PKCE) and keeps its own `tevrin.auth` cookie, so nothing behind sign-in changes. Supersedes D-1.0.0-2 and the §1 out-of-scope line on user sign-in | Ben asked; design recommended by Claude, agreed by Ben | agreed |
| D-1.0.0-72 | No fallback: `POST /api/auth/login` and `/register` are removed, and every environment, including the dev loop and CI's E2E job, runs `auth`. This is a recorded breaking change to `api.json` (rule 1) | Ben | agreed |
| D-1.0.0-73 | Only `tevrin-web` uses the authorization code flow in 1.0.0. "Sign in with Tevrin" for developer apps, consent screens and refresh tokens stay in 1.1.0 (D-1.0.0-45) | Claude | assumed |
| D-1.0.0-74 | Git-host sign-in stays in `api` and hands over to `auth` with a bound, single-use ticket (§4.125). The Git hosts' client secrets and the tokens a sign-in saves are encrypted with `api`'s key ring, which `auth` must not hold. This also leaves the Git-host OAuth apps' callback URLs unchanged | Claude | assumed |
| D-1.0.0-75 | `auth`'s Data Protection key ring lives in its own database table, protected by its encryption certificate, because `auth` has no volume. `api`'s file key ring is not moved | Claude | assumed |
| D-1.0.0-76 | Integration and E2E tests sign in through a test-only seam that can't be mapped in Production. The real flow has its own integration tests and one Playwright spec | Claude | assumed |
| D-1.0.0-77 | SDLC projects are **Build projects** in the UI, at `/build` (2026-12-10), with 308 redirects from `/projects…`. The API's `kind = sdlc` and `/api/projects` don't change | Ben | agreed |
| D-1.0.0-78 | The nav and Home put Engine projects before Build projects, following Ben's wish to make the engine the main part | Claude | assumed |
| D-1.0.0-79 | The marketing site presents **Tevrin Engine** and **Tevrin Build** and leads with the engine. It has no repository links or self-hosting copy and still says "free while in preview". This applies to the marketing site only: the docs keep their operator pages, GitHub links and "Edit this page" links | Ben; scope recommended by Claude, agreed by Ben | agreed |
| D-1.0.0-80 | Official pack guides live in `docs/packs/`, with redirects from their old `/guides/` URLs | Ben left the folder to Claude | agreed |
| D-1.0.0-81 | A Markdown run input is a JSON string on every API, which `api` and `consumer-api` already accept. The fix is in the UI. Webhook triggers keep their JSON body | Claude | assumed |
| D-1.0.0-82 | The hero copy in §7.1 is a starting point Ben may reword in review | Claude | assumed |
| D-1.0.0-83 | The `auth` pages are Razor Pages in `Tevrin.Auth` (part of ASP.NET Core, no new package), styled by one committed stylesheet made from the design system's tokens, so the frontend's Next.js build isn't involved | Claude | assumed |
| D-1.0.0-84 | FR-525 as built in M106: the run dialogs have no Insert skeleton button, because a template's skeleton isn't part of the compiled pipeline definition, and adding it there would change pinned definition hashes. The schedule form takes no inputs, so there was no schedule input to fix; a schedule made through the API gives a Markdown input as a JSON string (D-1.0.0-81). The shared Markdown editor still accepts a skeleton for later use | Claude (M106) | assumed |
| D-1.0.0-85 | FR-531 to FR-533 as built in M108: (1) outside Development and the E2E mode, `auth` also refuses to start with no redirect URI, or with a web client id starting `app_`; (2) in Development and Testing, with no `Auth:WebClient:ClientSecret`, the web client isn't synced and a warning is logged; (3) `/connect/token` requests for `tevrin-web` use their own per-IP limit (`WebTokenPerIpPerMinute`, default 600) instead of FR-477's 30 a minute per IP and per client, because every code exchange comes from `api`'s address. This amends FR-477 for that client only; the bucket is picked before authentication, so it only buys guesses at one strong secret; (4) `App:PublicBaseUrl` on `auth` is optional and falls back to the origin of the first redirect URI; (5) the pages use Geist when it is installed and the system font otherwise, with no font files served. The dev seed account signing in on `auth` is a dev-loop manual check | Claude (M108 review) | assumed |
| D-1.0.0-86 | FR-535 to FR-539 as built in M109: (1) the test seam is mapped in `Testing`, or in Development with `Testing:SignInSeam=true`, which is how CI's E2E job turns it on; anywhere else the flag stops `api` starting; (2) a link ticket counts wrong passwords in `password_attempts`, with one atomic update; (3) link completion continues at the ticket's saved authorize request on the issuer, so the original `returnUrl` carries on; it falls back to `/api/auth/signin?returnUrl=/home` only when the ticket kept none; (4) the 60-second ticket expiry also bounds the Link page's password post; (5) a Git-host failure during an IdP sign-in redirects to `/login?error=SIGN_IN_FAILED`; linking while signed in keeps its own error codes; (6) `api` refuses an unsigned identity token itself, because ASP.NET doesn't require signed tokens in the code flow; (7) the old `/login?link=` and `POST /api/auth/{gitlab,bitbucket}/link` routes stay for now, unused by the new flow | Claude (M109 review) | assumed |
| D-1.0.0-87 | FR-540 as built in M110: the `tevrin-web` client secret on Railway is one shared variable per environment, `TEVRIN_WEB_CLIENT_SECRET`, which Ben sets (`openssl rand -hex 32`) and `api` and `auth` reference. It isn't generated in `.railway/railway.ts`, because the IaC package's `randomString` derives from the environment name and isn't secret. `auth`'s redirect URIs come from `api`'s `App__PublicBaseUrl`; `api`'s `Auth__MetadataAddress` stays unset (D-1.0.0-63). The dev loop sets the secret with user-secrets on both hosts. The local-e2e overlay runs only `api` as Development with `Testing__SignInSeam=true` | Claude (M110) | assumed |
| D-1.0.0-88 | The rest of 1.0.0 is two build PRs: PR 9 (brand system, marketing site, `auth` pages, docs: M111–M113) and a new PR 10 (app UI: M114–M116). The release moves to M117 | Ben | agreed |
| D-1.0.0-89 | PR 10 is frontend only: the visual overhaul plus the agent patterns that existing data supports (status vocabulary, Waiting for you first, gate cards with consequences, Why panel, role cards, timeline, failure states, receipts, run header). A default approval mode per pack, run budgets with caps, pause and resume on live engine runs, and "Take over" wait for 1.1.0 | Ben | agreed |
| D-1.0.0-90 | The mark evolves: option B (one colour, one indigo signal segment, top-right) plus option C (the segments as the live indicator), and a small-size mark. B′ (amber) is not used, because amber is the warning colour. New sources live in `docs/1.0.0/brand/`, as `docs/0.6.0/brand/` is frozen | Ben (the folder: Claude) | agreed |
| D-1.0.0-91 | Geist only, with a headline and label treatment (two-tone headings, Geist Mono labels, tight tracking); no display face. System theme stays the default. Warm neutrals; indigo the one signal; cyan and the gradient retired. Marketing product previews are dark in both themes. The `auth` pages follow `prefers-color-scheme` | Ben | agreed |
| D-1.0.0-92 | The no-account sample is a replay of committed example data on `/demo`, validated against the careers schemas and labelled as a sample. No anonymous backend runs | Ben | agreed |
| D-1.0.0-93 | The hero headline is "AI workflows you can watch, approve and ship.", replacing D-1.0.0-82's. Ben may still reword it | Ben | agreed |
| D-1.0.0-94 | The home page has nine sections, not twelve. Build a workflow, Rules and Runs merge into one tabbed section; Share and Developers merge; Works with moves under the hero. Proof is honest and computed: no customer logos, quotes or invented numbers | Ben | agreed |
| D-1.0.0-95 | A `/pricing` page says Tevrin is free while in preview, with what you bring and the real limits. No prices, plans or billing. The 30-days' notice sentence is assumed until Ben confirms it (Q17) | Ben (the notice: Claude) | agreed · notice assumed |
| D-1.0.0-96 | Agents building PR 9 and PR 10, and the step reviewer, load the project skills in `.claude/skills/`: `ai-brand-direction` (M111), `ai-product-marketing-site` (M112) and `agent-app-ui` (M114–M116). Each skill's review checklist is part of the milestone's review | Claude | assumed |
| D-1.0.0-97 | The hero run and `/demo` use the job-application pack, whose gate "Review and send it yourself" shows a person deciding before anything is sent | Claude | assumed |
| D-1.0.0-98 | The marketing site never offers the Fake provider as a way to try Tevrin, because the hosted environments turn it off (FR-157, `.railway/railway.ts`). The free way to try is `/demo`. FR-560 and FR-562 amended on 2026-12-13; listing the Fake provider as a feature for tests and development stays | Claude (found in M112) | assumed |
| D-1.0.0-99 | Found in M112: the home page's tabs are a small WAI-ARIA tabs component, not Radix, because the S8 bundle test keeps `radix-ui` off `/`; and "no request to `/api`" on `/demo` means the replay itself, as the marketing shell checks the session on every page | Claude | assumed |
| D-1.0.0-100 | Found in M114: where a status filter offers both `active` and `running` (both "Running" in §4.127), they merge into one "Running" option that matches both; the API takes one status, so the list fetches both and is newest first within each page it loads, not across pages. The review run status and the stage-lane outcome words aren't in §4.127 and keep their words | Claude | assumed |
| D-1.0.0-101 | Found in M114: (1) the Runs empty state keeps the app's "Start run" label; (2) Home's "Waiting for you" and the Gates count cover gates only, because the API has no pending-inputs list; the inputs part waits for 1.1.0; (3) the shared table on versions, grants and Build agent runs, per-page padding and the axe pass in both themes are done in M116 | Claude | assumed |
| D-1.0.0-102 | Found in M115: Home's gate cards read each distinct pinned definition's `/graph` once (cached, shared with the gate inbox and run graph) to word Approve's consequence, rather than re-implementing the graph in the browser. Timeline verbosity is remembered per browser (localStorage), as there is no user-preferences API. Home's "Waiting for you" rows are compact gate cards: what is decided and what Approve does, linking to the full card (Reject's consequence, the Why panel and the actions) on the run or gate page | Claude | assumed |
| D-1.0.0-103 | **API gaps for 1.1.0 found in M115 (FR-568, FR-575; PR 10 changes no API, D-1.0.0-89):** `PipelineRunDto` has no approval mode, so the run header omits the three-position display; engine gates carry only `decidedByUserId` (cards say "you" or "a project member"); the engine timeline has no provider, no record of checks that passed and no exact input versions (the Why panel infers inputs from the pinned version or the newest before creation, and shows only rejected-validation and veto findings); no artefact records assumptions; Build artefacts have no passed checks (FR-76 warnings show as "Flagged") | Claude | assumed |
| D-1.0.0-104 | **API gaps for 1.1.0 from M116 (FR-569 role cards):** no agent provider anywhere; official packs' agents have no purpose, model or tools in the API; a run's pinned definition carries no tools; validator and veto agents aren't in the definition DTO; marketplace listings carry no agents and Build agent runs no role data, so neither shows role cards | Claude | assumed |
| D-1.0.0-105 | **FR-564/FR-574 axe coverage (M116):** the Playwright a11y spec checks Home, the gate inbox, the engine overview, run page and pack page, the apps list, the marketplace and the Build pages in light and dark. The pack builder Agents page, the canvas inspector, app access, Publish → Versions and app detail need a user pack and an app that the E2E fixture doesn't seed, so they are a manual check for PR 10 (axe or a contrast check in both themes) | Claude | assumed |
| D-1.0.0-106 | M83: the file-size ratchet compares the allowlist with `origin/main` (paths can't be added, counts can't rise); it starts doing so once the allowlist is on `main` | Claude | assumed |
| D-1.0.0-107 | M85: the shared `formatDuration(ms, { hours })` keeps both old outputs: the engine passes `hours: true` ("2 h 04 min"), the SDLC pages don't ("124 min 05 s"). `labels.ts` stays on the allowlist at 650 lines. The deploy jobs show in Actions as "Deploy preview / Deploy to Railway" and "Deploy production / Deploy to Railway"; the production approval prompt is on the called job | Claude | assumed |
| D-1.0.0-108 | M87 review: an SDLC gate's "Open run" link goes to the project Overview, because an SDLC project's run is its lifecycle (there is no Pipeline tab since FR-447). The `/engine` pack-source filter (own, official) filters the loaded page only; every pack is official in PR 2, and PR 3 adds a server-side `packKind` filter with user packs. `/engine` is noindexed like the other app routes (FR-221) | Claude | assumed |
| D-1.0.0-109 | M89b: snapshots use the definition hash's canonical JSON rules; a pipeline is hashed as its compiled definition, so canvas positions, titles and rule examples don't change the hash. Open for later milestones: the user-pack rules flag only a stage agent's `job_type` (bindings get job types from the pack source); a published id `<slug>.<key>` needs the dot allowed by the definition validator (M101); the canvas compiler writes `map.max_items` (engine default 1000, user-pack limit 200; M92); `rule:`, `compute:` and `fetch:` references are checked in PR 4 | Claude | assumed |
| D-1.0.0-110 | M89c: a blank engine project gets a user pack (title = project name, no slug). A draft pipeline's id is its key (the user-pack rules reject official names, and it resolves only in its own project). User-pack agent bindings get job type `user-agent.<stageId>.<agentKey>`; stages still run on `stage.run`. `GET /api/pipelines`, `…/definitions/{hash}` and `…/graph` take an optional `projectId` and return a user pack's pipelines only to that project's viewers. Canvas-mode pipelines are refused (400) until M92, and agents may name only pack tools (none until M91). A pack agent's `model` applies to stage agents; `agents:` bindings use the project's LLM settings. Stored JSON (schemas, flow configs) rejects exponents, `-0`, duplicate keys and NUL characters, so jsonb keeps the snapshot hash stable. Compiled versions are cached in size-limited LRU caches | Claude | assumed |
| D-1.0.0-111 | M90 backend: `POST …/pack/import` takes one zip or single files (multipart `files`). Every problem gives 400 `IMPORT_INVALID` with `problems[]`; replacing same-key components gives 409 `CONFLICT` (`reason: confirm_replace`, `replaces[]`) until resent with `?confirm=true`, then applies in one transaction. Export is deterministic (sorted entries, fixed timestamps), so export then import gives the same snapshot hash. A template's key comes from its file name; markdown and text templates live in `tevrin-pack.yaml`; an imported agent keeps the file's `prompt_version`. `source: import` creates an empty user pack, and the client then uploads. Tools import arrives with M91. `FlowCompiler` turns each flow kind into its §4.105 construct; the ensemble's fan-out stage carries an unused primary agent, because the engine requires one | Claude | assumed |
| D-1.0.0-112 | M91 backend: a tool's host is resolved once and every address must be public; the connection goes to the checked address (TLS keeps the URL host), with no proxy, redirects or cookies. Responses reach the model as `{status, body}` in `<tool_result trust="untrusted">`. Credential headers, secret-using headers and secret values are redacted in records, messages and test results. Run-time tools come from the pinned snapshot; secret values are read from the pack at call time (Data Protection purpose `Tevrin.Secrets.PackSecret`). An agent component's `tools` list is what it may call; a stage's YAML `tools:` still decides what the stage offers (the canvas compiler writes it in M92). Secret values ≤ 4,000 characters; only `provided_by: publisher` until PR 6. `Tools:Http:AllowPrivateNetworks` is true only in Development | Claude | assumed |
| D-1.0.0-113 | M92 backend: the canvas compiler orders stages by the success edges (ties by position, then id) and gives each agent stage its component's model and `tools:`. A reject edge defaults to 3 iterations, and the golden file is `Engine.Tests/Fixtures/canvas-review.pipeline.yaml` (§4.106). An imported YAML opens in canvas mode only if laying it out and compiling it reproduces the same definition; otherwise it stays `yaml`. Export writes a canvas pipeline's compiled definition. Draft runs follow FR-466: a draft snapshot holds only the pipelines that compile, so a valid pipeline runs while another has errors. `canRun` means at least one valid pipeline; `canPublish` needs every pipeline valid and no missing secrets (unconfirmed hosts are listed but don't block it). No rule produces warnings yet | Claude | assumed |
| D-1.0.0-114 | M92 frontend: the canvas editor is pack-agnostic in `src/engine/canvas/editor/`. Keyboard path: palette buttons add a node, the inspector's "Connect to…" adds an edge, outline rows select and delete, and arrows move the selected node. Undo and redo keep 100 steps, and typing in one field counts as one step. Autosave is a PUT 800 ms after the last change, one at a time; a 409 stops it, and the unsaved document is kept after Reload. Validation runs 400 ms after a change. Positions are saved as whole numbers. New pipelines default to Canvas, with YAML on request, and the UI doesn't convert between modes | Claude | assumed |
| D-1.0.0-115 | The signing and encryption certificates for `auth` were made by Ben for preview and production on 2026-12-06, and their variables set on `auth` (was Q2; M99c) | Ben | agreed |
| D-1.0.0-116 | The extra always-on container per environment is accepted for `auth` (was Q8; M99c). `consumer-api` is optional until `CONSUMER_ENABLED` is set | Ben | agreed |
| D-1.0.0-117 | API gaps for 1.1.0 found in M115b (FR-570–FR-572): no endpoint retries a failed stage or reruns a run with the same inputs, so a failed run offers "Show this stage's timeline" and Start run; Build `GATE_*` escalation events don't record their stage, so they get no gate-card link | Claude | assumed |

## 11. Open questions

Q1, Q3–Q6, Q9, Q10 and Q13–Q15 were answered on 2026-12-03 and are now D-1.0.0-43 to D-1.0.0-51 (Q9 is in D-1.0.0-28). Q2 and Q8 were answered on 2026-12-06 and are now D-1.0.0-115 and D-1.0.0-116. The numbers of the rest are unchanged.

| ID | Question | Who | Blocks |
| --- | --- | --- | --- |
| Q7 | Which deferred refactor comes next: the migration baseline, the SDLC slimming, the Git host consolidation, or moving persistence to its own project? Unanswered. Recommendation for now: the SDLC slimming, as its own release, because it removes the most duplicated code | Ben | nothing |
| Q11 | Should a publisher see anything about failures in consumers' runs (for example error codes per version), to fix their pack? Unanswered. Recommendation for now, which the spec applies: counts only | Ben | nothing |
| Q12 | Is it acceptable that a **Try** item which fails parity stays compiled in 1.0.0, rather than changing its behaviour slightly to fit a rule? Unanswered. Recommendation for now, which the spec applies: it stays compiled | Ben | nothing |
| Q17 | Should `/pricing` promise "When preview ends, we'll publish pricing at least 30 days before anything changes."? Unanswered. Recommendation for now, which the spec applies: yes, with 30 days | Ben | nothing (copy can change in review) |
| Q16 | Without a GitHub issues link, where should marketing visitors go with questions: the docs only, an email address, or a contact form? Unanswered. Recommendation for now, which the spec applies: the docs only | Ben | nothing |

## 12. Milestones and pull requests

1.0.0 ships as **ten build PRs and one release PR** (D-1.0.0-70, D-1.0.0-88). Each build PR has its own branch, goes through the commit gate, merges to `main` and deploys to `preview`.
- PR 2 to PR 6, and PR 7 to PR 10, each start from `main` after the one before has merged.
- PR 5 (auth and apps) doesn't depend on PR 2, PR 3 or PR 4. It could be built alongside them on its own branch, as long as it merged before PR 6 started.
- PR 7 to PR 9 were added on 2026-12-10, after PR 6 merged. PR 9 was widened and PR 10 added on 2026-12-13, from Ben's design research.

| PR | Branch | Milestones | What `preview` shows after it merges |
| --- | --- | --- | --- |
| 1 Foundations | `build/tevrin-1.0.0-foundations` | M83–M85 | Nothing new: 1.0.0 in the footer, same behaviour |
| 2 Engine projects | `build/tevrin-1.0.0-engine-projects` | M86–M88 | Two project lists, official packs in engine projects, the run graph, moved runs |
| 3 Pack builder | `build/tevrin-1.0.0-pack-builder` | M89–M92 | Build and run your own pack |
| 4 Rules | `build/tevrin-1.0.0-rules` | M93–M98 | Add checks, computations and data sources to a pack; the official packs run on rules |
| 5 Auth and apps | `build/tevrin-1.0.0-auth` | M99–M100 | The `auth` service; register apps and get tokens (no scopes to request yet) |
| 6 Marketplace and consumer API | `build/tevrin-1.0.0-marketplace` | M101–M105 | Publish, request access, call the `consumer-api` service; docs |
| 7 Markdown inputs and Build projects | `build/tevrin-1.0.0-build-projects` | M106–M107 | Markdown run inputs work; "Build projects" at `/build`; Engine projects first |
| 8 Web sign-in | `build/tevrin-1.0.0-web-sign-in` | M108–M110 | Sign-in, registration and sign-out on `auth.tevrin.benfielder.com` |
| 9 Brand, marketing and docs | `build/tevrin-1.0.0-site` | M111–M113 | The new mark and tokens on the marketing site and the `auth` pages; the Engine-first marketing site with the sample run and pricing; the docs brought up to date |
| 10 App UI | `build/tevrin-1.0.0-app-ui` | M114–M116 | The app on the new system: "Waiting for you" first, gate cards, the Why panel, role cards, the timeline beside the graph |
| Release | `release/1.0.0` | M117 | On Ben's confirmation, after PR 10 |

**PR 1: Foundations**
1. **M83 Start 1.0.0** (FR-430, FR-435, FR-436's check and allowlist): version, root docs, the ratchet, dead code.
2. **M84 Backend restructure** (after M83; FR-431–FR-434, FR-436's C# splits): `Tevrin.Hosting`, the persistence registration, the pack loader and `Tevrin.Packs.Hosting`, the error-code table.
3. **M85 Frontend and CI restructure** (after M83; FR-436's TypeScript splits, FR-437, FR-438, FR-439): formatters, `errors`, the wizard, the mocks, the reusable deploy workflow, and the proof of no behaviour change.

**PR 2: Engine projects**
4. **M86 Project kinds** (FR-440–FR-444): the column and migration, the create endpoint, settings, the kind rule, and the move of existing runs with §4.102's example as an integration test.
5. **M87 Engine project UI** (after M86; FR-445–FR-448, FR-451): navigation, lists, the pages built from the Pipeline view, the removed tab, the gate inbox.
6. **M88 Run graph** (after M87; FR-449, FR-450): `DefinitionGraph`, its endpoint, the read-only graph with live status.

**PR 3: Pack builder**
7. **M89 Dynamic packs in the engine** (FR-452, FR-463–FR-466): the pack tables, snapshots, the database pack source, version pinning, the user-pack rules, draft runs. Tested with packs created through the API before any UI exists.
8. **M90 Agents, artefact templates and flows** (after M89; FR-453, FR-454, FR-458, FR-462): CRUD, pages, import and export.
9. **M91 HTTP tools** (after M89; FR-455–FR-457): the rules, the executor against the fake server, secrets, the page and the test call.
10. **M92 Canvas** (after M90, M91, and M88 for the graph components; FR-459–FR-461, FR-467): the document, compile and diagnostics with the §4.106 golden file, the editor, `yaml` mode.

**PR 4: Rules**
11. **M93 Engine inputs and formulas** (FR-509–FR-511, FR-521): declared inputs for guards, handlers and rules; the formula language with §4.117's table; the function catalogue with §4.118's, taking over the packs' text tests.
12. **M94 Checks and the Rules page** (after M93; FR-512–FR-514, FR-520): the check kinds, rules as a component, examples and the tester, the catalogue endpoint, the canvas inspector.
13. **M95 Computations and data sources** (after M94; FR-515–FR-517): `compute` and `fetch` stages against the in-process fake server, pack secrets, official secrets and error codes, the canvas nodes, and the canvas inspector's rule picker (D-1.0.0-57).
14. **M96 Convert careers and studio** (after M95; FR-518, FR-519): every Convert and Try item of the two packs under the parity rule, aliases, and the deleted inputs sources.
15. **M97 Convert forecasting, markets and coach** (after M95; FR-518, FR-519): the same, with the data sources tested on the adapters' recorded fixtures; coach reads its inputs through FR-509. M96 and M97 don't depend on each other; build them one at a time, because both touch `Tevrin.Packs.Hosting`.
16. **M98 Clean-up and guide** (after M96, M97; FR-518, FR-520): delete what no compiled item needs, including a desk's market data adapter once all its items pass parity, update the five pack guides, write the rules guide, and record every item's outcome in PROGRESS.md.

**PR 5: Auth and apps**
17. **M99 Auth host** (FR-468–FR-471, FR-477, FR-478): the project, OpenIddict, keys, the store and its migration, hardening, the image mode, Kubernetes, Railway and CI. Before the first `auth` deploy the agent stops and asks Ben for Q2 (certificates) and Q8 (Railway plan), and for the DNS records of D-1.0.0-43, and moves the preview `web` domain (D-1.0.0-55) in the same pass.
18. **M100 Developer apps** (after M99; FR-472–FR-476): the app entity and API, credentials, the registration endpoint and initial access tokens, the Apps pages.

**PR 6: Marketplace and consumer API**
19. **M101 Publishing** (FR-479–FR-485, FR-522): versions, listings, withdraw, invites, email verification, official listings, the marketplace pages.
20. **M102 Access** (after M101; FR-486–FR-488, FR-523): grants, scope permissions, block and unblock, the publisher's view, with §4.108–§4.110 as tests.
21. **M103 Consumer host** (after M102; FR-489–FR-497, FR-499, FR-501, FR-502, FR-524): the project, validation, the §4.111 decision, endpoints, workspaces, idempotency, limits, the contract, the LLM binding, the live relay, the deploy and the E2E spec.
22. **M104 App runs and webhooks** (after M103; FR-498, FR-500): deliveries, the app's runs, access and webhooks pages.
23. **M105 Docs** (after M104; FR-503–FR-507): the guides, the references, the architecture and operations pages, the sample app.

**PR 7: Markdown inputs and Build projects**
24. **M106 Markdown run inputs** (FR-525, FR-526): the shared Markdown editor, `InputEditor`'s `format`, the three dialogs, and the integration tests through `api` and `consumer-api`.
25. **M107 Build projects** (after M106; FR-527–FR-529): labels, the `/build` routes and the `server.ts` redirects with §4.124 as tests, links built by `api`, the nav order, and the unit and E2E tests that name them.

**PR 8: Web sign-in** (before it merges, Ben confirms `auth` is live on preview)
26. **M108 Authorization on `auth`** (FR-530–FR-534): the code flow and end-session, the `tevrin-web` client sync, the Razor sign-in pages with §7.2's copy, accounts moved to `Tevrin.Platform`, `tevrin.idp`, and the key ring table and its migration.
27. **M109 `api` as the client** (after M108; FR-535–FR-538): the OIDC handler, sign-out, `sign_in_providers`, the Git-host tickets and their migration with §4.125 as tests, the removed endpoints and the contract regenerated, and the web app's `/login` and `/register` redirect pages.
28. **M110 Tests and deploy** (after M109; FR-539, FR-540): the integration tests of the real flow, the test seam and `ApiSession`, `auth` in the E2E job with the Playwright spec, the dev loop, Kubernetes, Railway variables, the `deploy.yml` check, and the smoke and perf helpers.

**PR 9: Brand, marketing and docs** (agents load the skills of D-1.0.0-96)
29. **M111 Brand system** (FR-551–FR-558): the geometry and small mark, `brand-assets.ts` writing `docs/1.0.0/brand/` and `public/` (including the run-state icons and `og.png`), the §7.3 tokens with their tests, the type treatment and `Heading`, `SegmentIndicator` with §4.126 as tests, the motion rule and its test, the generated `auth.css` and the restyled `auth` pages, `docs/brand.md` and the docs site logo.
30. **M112 Marketing site** (after M111; FR-541–FR-547, FR-559–FR-563): the nine-section home page with the hero run and proof strip, the five product pages, How it works, `/demo`, `/pricing`, Copy setup prompt, the removals, navigation and metadata, the Security, Integrations and FAQ content, and the tests.
31. **M113 Docs** (after M112; FR-548–FR-550): the `docs/packs/` section with redirects, every page of FR-549, and the terms check.

**PR 10: App UI** (agents load `agent-app-ui`; `api.json` doesn't change)
32. **M114 Shell, status and Home** (FR-564–FR-566, FR-573, FR-574): `app-routes.txt` first; the shell and shared components on the new system; `src/lib/status.ts` with §4.127 as tests, used everywhere; Home's "Waiting for you" and the Gates count; the empty states.
33. **M115 Runs, gates and artefacts** (after M114; FR-567, FR-568, FR-570–FR-572, FR-575): the run header, the timeline beside the graph, the gate-edge gap in the run graph (FR-556), gate cards, the Why panel, `FailureCallout` and the errors table's "what you can do", receipts; the run-state tab icons wired in.
34. **M116 Builder, apps, marketplace and Build projects** (after M115; FR-569, FR-564, FR-574): role cards, and every remaining page restyled: the pack builder pages and canvas chrome, apps, marketplace, Build project pages, settings, admin and account. Then the FR-574 check over the whole app, and the axe pass in both themes.

**Release**
35. **M117 Release 1.0.0** (after M116, on Ben's confirmation; FR-508). Manual checks for Ben:
    - Before PR 8 merges: `auth` live on preview (`AUTH_ENABLED=true`). After it deploys, sign in with a password and with GitHub, sign out, register a second account, and confirm an old `/projects/…` link lands on `/build/…`.
    - Start a run of a pack with a Markdown input (the incident notes pipeline) on preview.
    - Read the new marketing site on desktop and phone, and reword the hero if wanted (D-1.0.0-93). Check LCP on `/` from a phone on preview (target under 2.5 s), and play `/demo` to the end.
    - Look at the new mark at 16 px in a browser tab, on the `auth` pages, and in both themes. Answer Q17.
    - After PR 10 on preview: walk a run from start to its gate as Owner and as Viewer ("Waiting for you" vs "Waiting for approval"), and check the tab icon, Home and the Gates count. Then use each part of the app once to confirm nothing went missing.
    - Q2 and Q8 before the PR 5 and PR 6 deploys; DNS for the four domains of D-1.0.0-43.
    - Set a consumer-provided secret for an app, run the workflow, then publish a version that sends the secret to a new host and confirm the run is refused until the app's owner confirms.
    - After PR 2 on preview: every moved run opens in its engine project, and an existing webhook still starts a run.
    - Build a pack on the canvas, run it, approve its gate.
    - A tool test call against a real public endpoint, and one against a private address (blocked).
    - After PR 4 on preview: a forecast on a live Polymarket market and a market-research run, compared with a 0.9.0 run of the same inputs; a 0.9.0 forecast still waiting on resolution gets its next daily check.
    - Build a check and a computation on the Rules page and see a finding sent back to an agent.
    - Publish privately, invite a second account, and confirm a third account gets 404.
    - Run the integration guide's quick start against preview with a real LLM key.
    - Rotate the signing certificate on preview following the operations page.
    - The Docker Desktop redeploy and smoke test with all three hosts.
