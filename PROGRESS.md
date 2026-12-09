# Build progress (1.0.0)

Spec: [`SPEC.md`](SPEC.md) (1.0.0; 0.1.0–0.9.0 in `docs/`) · Stack: `STACK.md` · Branch: `build/tevrin-1.0.0-foundations` (PR 1: M83–M85, from `main` 4d94556, merged in #72), then `build/tevrin-1.0.0-engine-projects` (PR 2: M86–M88, from `main` fb66f28, merged in #73), then `build/tevrin-1.0.0-pack-builder` (PR 3: M89–M92, from `main` f8a5d1a, merged in #74), then `build/tevrin-1.0.0-rules` (PR 4: M93–M98, from `main` a05cb4a, merged in #77), then `build/tevrin-1.0.0-auth` (PR 5: M99–M100, from `main` 7fa6b22, merged in #78), then `build/tevrin-1.0.0-marketplace` (PR 6: M101–M105, from `main` e5cbf74, which includes the Next.js 16.5.0 security upgrade, #80) · Started: 2026-12-03 · Base: 4d94556

1.0.0 ships as six build PRs and a release PR (SPEC §12). Each PR has its own branch from `main` after the previous one merges.

**Gate:** GitHub Actions CI on the pushed head commit, after a static `stack-reviewer` pass (CLAUDE.md "Commit gate").
Agents never run the full gate, Docker, Testcontainers or E2E locally.

**Invariant for PR 1:** no behaviour change (FR-439). `openapi/api.json` is unchanged (its `info.version` is the fixed string `v1`), definition hashes and characterisation snapshots are unedited, and no migration is added.

## Environment
- Packs (STACK.md): `fe-nextjs`, `be-aspnet`, `data-efcore-postgres`, `vcs-github`, `deploy-railway`, `local-docker-desktop-k8s`. All installed.
- Tools: .NET SDK 10.0.402, Node 24.14.1.
- Local: Docker Desktop Kubernetes is **manual checks only** (Ben).
- VCS CLI auth: gh yes (BenFielder1). Railway deploys run only through `.github/workflows/deploy.yml`.

## Requirements
| ID | Summary | Spec § | Layer(s) | Phase | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- |
| FR-430 | Start 1.0.0 | 3.1 | docs + backend + frontend | M83 | done | a5b0953, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47107421623) |
| FR-431 | Shared hosting library | 3.1 | backend | M84 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-432 | Slim persistence registration | 3.1 | backend + data | M84 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-433 | One official pack loader | 3.1 | backend | M84 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-434 | One error-code table | 3.1 | backend | M84 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-435 | Remove dead code | 3.1 | backend + frontend | M83 | done | a5b0953, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47107421623) |
| FR-436 | File-size ratchet | 3.1 | backend + frontend + CI | M83 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-437 | Shared frontend formatters | 3.1 | frontend | M85 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-438 | One deploy job | 3.1 | CI | M85 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-439 | Proof of no behaviour change | 3.1 | backend + CI | M85 | done | ef632a6 + 860574b, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844) |
| FR-440 | Project kind | 3.2 | backend + data | M86 | done | |
| FR-441 | Create an engine project | 3.2 | backend + frontend | M86 | done | |
| FR-442 | Engine project settings | 3.2 | backend + frontend | M86 | done | |
| FR-443 | Kind rules on runs | 3.2 | backend | M86 | done | |
| FR-444 | Move existing non-SDLC runs | 3.2 | backend + data | M86 | done | |
| FR-445 | Navigation and lists | 3.2 | frontend | M87 | done | |
| FR-446 | Engine project pages | 3.2 | frontend | M87 | done | |
| FR-447 | Remove the SDLC Pipeline tab | 3.2 | frontend | M87 | done | |
| FR-448 | Gate inbox for every kind | 3.2 | backend + frontend | M87 | done | |
| FR-449 | Definition graph | 3.2 | backend | M88 | done | |
| FR-450 | Run graph | 3.2 | frontend | M88 | done | |
| FR-451 | Official packs in engine projects | 3.2 | frontend | M87 | done | |
| FR-452 | User pack | 3.3 | backend + data | M89 | done | |
| FR-453 | Agents | 3.3 | backend + frontend | M90 | done | |
| FR-454 | Artefact templates | 3.3 | backend + frontend | M90 | done | |
| FR-455 | HTTP tools | 3.3 | backend + frontend + data | M91 | done | |
| FR-456 | HTTP tool runtime | 3.3 | backend | M91 | done | |
| FR-457 | Test a tool | 3.3 | backend + frontend | M91 | done | |
| FR-458 | Communication flows | 3.3 | backend + frontend | M90 | done | |
| FR-459 | Pipelines | 3.3 | backend + data | M92 | done | |
| FR-460 | Compile and validate | 3.3 | backend | M92 | done | |
| FR-461 | Canvas editor | 3.3 | frontend | M92 | done | |
| FR-462 | Import and export | 3.3 | backend + frontend | M90 | done | |
| FR-463 | Pack snapshots | 3.3 | backend + data | M89 | done | |
| FR-464 | Dynamic packs in the engine | 3.3 | backend + data | M89 | done | |
| FR-465 | User-pack rules | 3.3 | backend | M89 | done | |
| FR-466 | Draft runs | 3.3 | backend + frontend | M89 | done | |
| FR-467 | Pack readiness | 3.3 | backend + frontend | M92 | done | |
| FR-468 | The auth host | 3.4 | backend | M99 | done | c05eaa9 … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-469 | Tokens and keys | 3.4 | backend + deploy | M99 | done | c05eaa9 … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-470 | Scopes at the token endpoint | 3.4 | backend | M99 | done | c05eaa9 … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-471 | OpenIddict store | 3.4 | backend + data | M99 | done | c05eaa9 … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-472 | Developer apps | 3.4 | backend + data | M100 | done | 1b6396d … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-473 | Credentials | 3.4 | backend | M100 | done | 1b6396d … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-474 | Dynamic client registration | 3.4 | backend | M100 | done | 1b6396d … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-475 | Initial access tokens | 3.4 | backend + data | M100 | done | 1b6396d … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-476 | Apps pages | 3.4 | frontend | M100 | done | 1b6396d … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-477 | Auth host hardening | 3.4 | backend | M99 | done | c05eaa9 … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-478 | Run and deploy the auth host | 3.4 | deploy + CI | M99 | done | c05eaa9 … bb847f4, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022) |
| FR-479 | Publish a version | 3.5 | backend + data | M101 | todo | |
| FR-480 | Listing | 3.5 | backend + frontend + data | M101 | todo | |
| FR-481 | Withdraw | 3.5 | backend | M101 | todo | |
| FR-482 | Private invite list | 3.5 | backend + frontend + data | M101 | todo | |
| FR-483 | Verified email | 3.5 | backend + frontend | M101 | todo | |
| FR-484 | Official packs in the marketplace | 3.5 | backend | M101 | todo | |
| FR-485 | Marketplace pages | 3.5 | frontend | M101 | todo | |
| FR-486 | Request access | 3.5 | backend + data | M102 | todo | |
| FR-487 | Remove, block and unblock | 3.5 | backend | M102 | todo | |
| FR-488 | Publisher's view | 3.5 | backend + frontend | M102 | todo | |
| FR-489 | The consumer host | 3.6 | backend | M103 | todo | |
| FR-490 | Authorisation | 3.6 | backend | M103 | todo | |
| FR-491 | Discover | 3.6 | backend | M103 | todo | |
| FR-492 | Start a run | 3.6 | backend + data | M103 | todo | |
| FR-493 | Read runs | 3.6 | backend | M103 | todo | |
| FR-494 | Act on runs | 3.6 | backend | M103 | todo | |
| FR-495 | Errors and limits | 3.6 | backend | M103 | todo | |
| FR-496 | Contract | 3.6 | backend + CI | M103 | todo | |
| FR-497 | LLM binding for app runs | 3.6 | backend + frontend + data | M103 | todo | |
| FR-498 | App webhooks | 3.6 | backend + frontend + data | M104 | todo | |
| FR-499 | Live updates across hosts | 3.6 | backend | M103 | todo | |
| FR-500 | App runs in Tevrin | 3.6 | frontend + backend | M104 | todo | |
| FR-501 | Run and deploy the consumer host | 3.6 | deploy + CI | M103 | todo | |
| FR-502 | Host boundaries | 3.6 | backend | M103 | todo | |
| FR-503 | Integration guide | 3.7 | docs | M105 | todo | |
| FR-504 | API and auth reference | 3.7 | docs + CI | M105 | todo | |
| FR-505 | Builder and marketplace guides | 3.7 | docs | M105 | todo | |
| FR-506 | Architecture and operations | 3.7 | docs + deploy | M105 | todo | |
| FR-507 | Sample app | 3.7 | docs | M105 | todo | |
| FR-508 | Release 1.0.0 | 3.7 | docs + deploy | M106 | todo | |
| FR-509 | Inputs from the engine | 3.8 | backend | M93 | done | 8367766 + ec86d08, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47517515174) |
| FR-510 | Formula language | 3.8 | backend | M93 | done | 8367766 + ec86d08, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47517515174) |
| FR-511 | Function catalogue | 3.8 | backend | M93 | done | 8367766 + ec86d08, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47517515174) |
| FR-512 | Check kinds | 3.8 | backend | M94 | done | 0f37b06, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47552425103) |
| FR-513 | Rules in a pack | 3.8 | backend + frontend + data | M94 | done | 0f37b06, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47552425103) |
| FR-514 | Examples and the rule tester | 3.8 | backend + frontend | M94 | done | 0f37b06, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47552425103) |
| FR-515 | Computations | 3.8 | backend | M95 | done | d74f48e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47643531186) |
| FR-516 | Data sources | 3.8 | backend | M95 | done | d74f48e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47643531186) |
| FR-517 | Official secrets and error codes | 3.8 | backend + deploy | M95 | done | d74f48e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47643531186) |
| FR-518 | Convert the official packs | 3.8 | backend | M96 | done | db3269b … 8417d1d, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47671257687) |
| FR-519 | Old runs keep working | 3.8 | backend | M96 | done | db3269b + M97, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47668948491) |
| FR-520 | Catalogue endpoint and docs | 3.8 | backend + frontend + docs | M94 | done | 0f37b06 … 8417d1d, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47671257687) |
| FR-521 | Safety of rules | 3.8 | backend | M93 | done | 8367766 + ec86d08, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47517515174) |
| FR-522 | Who provides a secret | 3.9 | backend + frontend + data | M101 | todo | |
| FR-523 | A consumer's values | 3.9 | backend + frontend + data | M102 | todo | |
| FR-524 | Using the right value | 3.9 | backend | M103 | todo | |

## Phases
**PR 1: Foundations** (`build/tevrin-1.0.0-foundations`)
- [x] M83 Start 1.0.0 — FR-430, FR-435, FR-436 (check and allowlist) — a5b0953 ([CI 47107421623](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47107421623))
  - [x] a. Version 1.0.0 in the three sources, changelog entry `date: null` with a Breaking highlight; CLAUDE.md and STACK.md say 1.0.0 is being built (FR-430)
  - [x] b. Dead code: backfill services, second `prettyJson`, unused `navigation.ts` compatibility hooks; upgrade page (FR-435)
  - [x] c. `scripts/ci/check-file-size.sh`, `scripts/ci/file-size-allowlist.txt`, CI step (FR-436)
- [x] M84 Backend restructure — FR-431–FR-434, FR-436 (C# splits) — ef632a6
- [x] M85 Frontend and CI restructure — FR-436 (TypeScript splits), FR-437, FR-438, FR-439 — ef632a6 + 860574b ([CI 47118085844](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47118085844); ef632a6's run 47115416437 failed only the FR-329 names check, on a PROGRESS note quoting the old test-folder name)
- [x] Build PR 1 to `main`: [#72](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/pull/72), head dd00706 (CI green on 860574b, run 47118085844)

**PR 2: Engine projects** (`build/tevrin-1.0.0-engine-projects`)
- [x] M86 Project kinds — FR-440–FR-444 (9248c0b + fix b8c44bd; CI green with M87: https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47183518778)
  - [x] a. `projects.kind`, `pack_id`, the official `packs` rows, the list filter, `POST /api/engine-projects`, the kind rule, settings, the run move (§4.102)
  - [x] b. `DefinitionGraph.From` (pure, FR-449 domain part; started early, no contract change)
- [x] M87 Engine project UI — FR-445–FR-448, FR-451 (047ca97; CI green: https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47183518778)
- [x] M88 Run graph — FR-449 (endpoint), FR-450 (01bcd2c; [CI 47193917334](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47193917334))
- [x] Build PR 2 to `main`: [#73](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/pull/73) (CI green on 01bcd2c, run 47193917334), merged as f8a5d1a

**PR 3: Pack builder** (`build/tevrin-1.0.0-pack-builder`)
- [x] M89 Dynamic packs in the engine — FR-452, FR-463–FR-466 (7a31381 + fix 824f2df; [CI 47305821242](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47305821242))
  - [x] a. Data: `packs` user columns, `pack_agents`, `pack_artifact_templates`, `pack_tools`, `pack_secrets`, `pack_flows`, `pack_pipelines`, `pack_versions`, `pipeline_runs.pack_version_id` (§5)
  - [x] b. Domain: keys and limits (§4.103), canonical snapshot and hash (§4.104), user-pack rules (§4.105, `DEF_USER_PACK_*`)
  - [x] c. Runtime and API: blank projects get a user pack, `GET/PATCH …/pack`, component CRUD (agents, artefact templates, flows, pipelines in `yaml` mode), the database pack source, version pinning, draft runs
- [x] M90 Agents, artefact templates and flows — FR-453, FR-454, FR-458, FR-462 (40ff9fa + fix d2cb314; [CI 47343231297](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47343231297))
- [x] M91 HTTP tools — FR-455–FR-457 (40ff9fa + fix d2cb314; [CI 47343231297](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47343231297))
- [x] M92 Canvas — FR-459–FR-461, FR-467 (8517da9 + fix 1fd4e5b; [CI 47403805534](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47403805534))
- [x] Build PR 3 to `main`: [#74](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/pull/74) (CI green on 1fd4e5b, run 47403805534), merged as a05cb4a

**PR 4: Rules** (`build/tevrin-1.0.0-rules`)
- [x] Preview domains moved under `tevrin.benfielder.com` in SPEC (D-1.0.0-43, D-1.0.0-55) — 5bc9aae
- [x] M93 Engine inputs and formulas — FR-509–FR-511, FR-521 (reviewed: 1 Critical, 2 Major, 4 Minor, all fixed) — 8367766 + fix ec86d08, CI green: run 47517515174
  - [x] a. Formula language (§4.117), function catalogue (§4.118), safety limits (pure, `Tevrin.Engine.Domain`)
  - [x] b. Declared inputs for rules, guards and handlers (§4.120, FR-509)
- [x] M94 Checks and the Rules page — FR-512–FR-514, FR-520 — 0f37b06, CI green: run 47552425103
  - [x] a. Engine: check kinds, `{ rule: … }` references, counters (reviewed: 0 Critical, 3 Major, 6 Minor, all fixed) — e7107ed, CI green: run 47531337961
  - [x] b. Rules component (reviewed: 0 Critical, 1 Major, 6 Minor, all fixed): table, migration, CRUD, import/export, tester, catalogue endpoint, generated `docs/reference/rules.md`
  - [x] c. Rules page, tester UI, completion, canvas inspector read-only (picker in M95, D-1.0.0-57) (reviewed: 0 Critical, 4 Major, 7 Minor, all fixed)
- [x] M95 Computations and data sources — FR-515–FR-517 — d74f48e, CI green: run 47643531186
  - [x] a. Engine and API: `compute` and `fetch` rules, official secrets and error codes (reviewed: 0 Critical, 5 Major, 7 Minor, all fixed) — 58a9053 + fix 6ab4b5e, CI green: run 47577540869
  - [x] b. Canvas: compute and data source nodes, the inspector's rule picker (D-1.0.0-57) (reviewed: 0 Critical, 0 Major, 5 Minor, all fixed)
- [x] M96 Convert careers and studio — FR-518, FR-519 — db3269b, CI green: run 47660523157
  - [x] a. Aliases (FR-519) and careers (reviewed: 0 Critical, 0 Major, 6 Minor, all fixed): 5 converted, 5 compiled; fit-evidence reverted to compiled in M97 under D-1.0.0-58 (4 converted, 6 compiled)
  - [x] b. Studio (reviewed: 0 Critical, 1 Major, 2 Minor, fixed by keeping package-rules compiled): 1 converted, 5 compiled
- [x] M97 Convert forecasting, markets and coach — FR-518, FR-519 — 46a4bf6, 8adbd7a, 7257805, a0421ce, cefe3a8; CI green on cefe3a8: run 47668948491 (the runs on 7257805 and a0421ce were cancelled by the next push)
  - [x] a. Forecasting (reviewed: 0 Critical, 0 Major, 3 Minor, fixed or recorded as D-1.0.0-58): 3 converted, 5 compiled
  - [x] b. Markets (reviewed: 0 Critical, 0 Major, 2 Minor — test coverage, and the guide for M98): 2 converted, 4 compiled; careers fit-evidence reverted to compiled under D-1.0.0-58
  - [x] c. Coach (inputs through FR-509; reviewed: 0 Critical, 0 Major, 2 Minor, fixed or recorded): stays compiled, `impulse-coach` version 2
- [x] M98 Clean-up and guide — FR-518, FR-520 — 8417d1d, CI green on 19d4523: run 47671257687 (reviewed: 0 Critical, 0 Major, 5 Minor, all fixed; the guide's three rules parse and pass their examples)
- [x] Build PR 4 to `main`: #77 (opened 2026-12-06)

**PR 5: Auth and apps** (`build/tevrin-1.0.0-auth`)

- [x] M99 Auth host — FR-468–FR-471, FR-477, FR-478 — c05eaa9 + fixes in 1b6396d, a6303f3, bb847f4; CI green on bb847f4: [run 47698695022](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022)
  - [x] a. Backend: the `auth` host, OpenIddict, keys, the store and its migration, hardening, the image mode
  - [x] b. Deploy and CI: Kubernetes, Railway IaC, CI; operations page (a and b reviewed together: 0 Critical, 1 Major — the per-client token limit counted claimed client ids before authentication — and 5 Minor, all fixed)
  - [x] c. Before the first `auth` deploy (2026-12-06): Ben made the certificates for preview and production (Q2) and created the `auth` services (Q8: the extra container accepted), set their variables and added `auth.tevrin.benfielder.com` and `auth.tevrin.dev` (both active). Still to do: `AUTH_ENABLED=true` per GitHub environment after the merge; `App__AuthBaseUrl`/`App__ConsumerBaseUrl` on production `api`; the preview `web` move (D-1.0.0-55, README step 9)
- [x] M100 Developer apps — FR-472–FR-476 — 1b6396d + fixes a6303f3, bb847f4; CI green on bb847f4: [run 47698695022](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/47698695022)
  - [x] a. Backend: apps API, credentials, `/connect/register`, initial access tokens (reviewed: 0 Critical, 1 Major — spec not updated, now D-1.0.0-59 — and 6 Minor, all fixed)
  - [x] b. Apps pages (reviewed: 0 Critical, 0 Major, 5 Minor, all fixed)
- [x] Build PR 5 to `main`: #78 (opened 2026-12-06)

**PR 6: Marketplace and consumer API** (`build/tevrin-1.0.0-marketplace`)

- [ ] M101 Publishing — FR-479–FR-485, FR-522
  - [x] 0. `Tevrin.Platform` and `Tevrin.Platform.Domain` (SPEC §9.2); the developer-app rules and store move there (no behaviour change) — c41400f8, reviewed (no findings), CI green: [run 48006869146](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/48006869146)
  - [ ] a. Backend: versions, listings, withdraw, official listings, who provides a secret
  - [ ] b. Backend: invites, verified email, listing visibility (§4.108), marketplace browse
  - [ ] c. Pages: marketplace, the Publish page, the Account email state, secret settings
- [ ] M102 Access — FR-486–FR-488, FR-523
- [ ] M103 Consumer host — FR-489–FR-497, FR-499, FR-501, FR-502, FR-524
- [ ] M104 App runs and webhooks — FR-498, FR-500
- [ ] M105 Docs — FR-503–FR-507
- [ ] Build PR 6 to `main`

**Release:** M106 (SPEC §12), on Ben's confirmation.

## Decisions
- 2026-12-03 — D-1.0.0-1 to D-1.0.0-54 are in SPEC §10 (three interviews and Ben's answers to the open questions) — Ben and Claude — SPEC updated: yes

- 2026-12-03 — M83: the start-up backfills removed are `LlmCredentialLast4Backfill` (added 0.2.0, fills 0.1.0 data) and `PipelineRunBackfillService` (added 0.7.0, fills 0.6.1 data). The lazy run creation for a project with no runs stays: the SDLC dual write and three tests use it. `openapi/api.json` has no diff (its `info.version` is the fixed `v1`), so FR-439 says "unchanged". The empty test folders from before the rename were already gone; the spec no longer names them, so the FR-329 names check passes — Claude — SPEC updated: yes (FR-435, FR-439, §9.4, D-1.0.0-48)
- 2026-12-03 — M83: the file-size ratchet compares the allowlist with `origin/main` (paths can't be added, counts can't rise); it starts doing so once the allowlist is on `main` — Claude — SPEC updated: no

- 2026-12-03 — M84: `AddTevrinInfrastructure(services, configuration)` now takes the configuration and calls `AddTevrinPersistence()`, which registers Data Protection; its hosted key-ring service now starts before the SDLC re-pin and stack catalog start-up (no observable effect; the job worker still starts after the re-pin). `Tevrin.Hosting` has `UseTevrinSecurityHeaders`, but `Tevrin.Api` doesn't call it because `server.ts` sets those headers. The request-scope logger category is now `Tevrin.Hosting.RequestLogScope`. Market data adapters are bound by the host next to `AddOfficialPacks()`. The packs keep public `OpenDefinition`/`ReadText` as one-line calls into `EmbeddedPack`, because the pinned hash tests call them — Claude — SPEC updated: yes (FR-432)
- 2026-12-03 — M85: the shared `formatDuration(ms, { hours })` keeps both old outputs: the engine passes `hours: true` ("2 h 04 min"), the SDLC pages don't ("124 min 05 s"). `labels.ts` stays on the allowlist at 650 lines. The deploy jobs show in Actions as "Deploy preview / Deploy to Railway" and "Deploy production / Deploy to Railway"; the production approval prompt is on the called job — Claude — SPEC updated: no

- 2026-12-03 — PR 2 start: SPEC §5 doesn't say how an engine project names its official pack. `projects` gains a nullable `pack_id` → `packs`; `packs` (SPEC §5) is created in PR 2 with one `official` row per official pack (coach, careers, studio, forecasting, markets; no project). PR 3 adds user packs to the same table. `app` projects (PR 6) use the same column — Claude — SPEC updated: yes (§5)
- 2026-12-03 — PR 2: `POST /api/engine-projects` accepts only `source: { type: "official" }` until PR 3 adds user packs (FR-452). `blank` and `import` give 400 `VALIDATION` until then, and `/engine/new` offers only the official packs. FR-448's app rows come with app workspaces in PR 6 — Claude — SPEC updated: yes (FR-441, FR-448 notes)

- 2026-12-03 — M86b graph: gates are attributes of the stage they guard (a §4.53 gate guards entry and has no id); approval-only stages are `gate` nodes; groups are their stage's node with synthetic member ids (`forecast/forecaster-news`); `loop:` is a `route` edge with label and cap; `on_invalid` → `invalid` edge only for `then: fail`; the SDLC graph has no reject edges (its gate rejections are host-handled); edge kind `follow_up` on the wire — Claude — SPEC updated: yes (§4.106)
- 2026-12-03 — M86: SDLC columns stay NOT NULL with neutral defaults for engine projects (nullable would make `ProjectDto` fields optional, a breaking contract change). The entity is `PackRecord` (`Pack` clashes with the `Tevrin.Pack` namespace); official packs are seeded in the migration with fixed GUIDs and have null `created_by`; `packs.created_at` added. FR-442 is an endpoint filter: git, stack, deployment, database and migration endpoints give 409 `PROJECT_KIND_MISMATCH` on engine projects. The kind check order is `NOT_FOUND`, `PROJECT_KIND_MISMATCH`, `RUN_CONTROLLED_BY_HOST`; a mismatched webhook call is rejected and a mismatched schedule fire records a failure — Claude — SPEC updated: yes (§4.101, §5)

- 2026-12-03 — M87: additive APIs for the UI — `GET /api/packs`, `ProjectSummaryDto.pendingGates`, `ProjectDto.movedTo` (`packId` is the official pack id string, e.g. `coach`; visible when the caller is a member of the target or an Admin), `PipelineGateInboxItemDto.projectKind`. Engine project names are limited to 100 characters, like SDLC projects; a moved project's name `"<P> · <K title>"` shortens P with "…" to fit. Inside an engine project the sidebar is the one nav (Overview, Runs, Project artifacts, Triggers for Owners, Pack for official packs, Settings); Project artifacts are also on the Runs page — Claude — SPEC updated: yes (§6)

- 2026-12-03 — M87 review: an SDLC gate's "Open run" link goes to the project Overview, because an SDLC project's run is its lifecycle (there is no Pipeline tab since FR-447). The `/engine` pack-source filter (own, official) filters the loaded page only; every pack is official in PR 2, and PR 3 adds a server-side `packKind` filter with user packs. `/engine` is noindexed like the other app routes (FR-221) — Claude — SPEC updated: no

- 2026-12-03 — M88: the graph components live in `src/engine/canvas/` (SPEC §7). A stage not yet entered reads "Pending", the stage table's word (FR-450 amended). Graph is the default view; the Graph/List choice is kept per browser. `@xyflow/react` 13.0.3 (MIT) loads only on the Runs and Pack pages; the layout is a small pure function (columns by longest path over success and follow-up edges). Selecting a node focuses its newest timeline entry, not the URL — Claude — SPEC updated: yes (FR-450)

- 2026-12-03 — M89a: deleting an engine project deletes its user pack (`packs.project_id` cascades), and with it the components and `pack_versions`; §5's restrict on `pack_versions` would make an engine project with a draft run impossible to delete. `pipeline_runs.pack_version_id` is NO ACTION, so a version that another project's run pins still blocks the delete, while a project's own runs and versions go together. A pack bound to another project (`projects.pack_id` restrict) also blocks it. Draft snapshots are unique per (`pack_id`, `content_hash`); published versions always get their own row. Pack secret values use the Data Protection secret protectors, like LLM credentials — Claude — SPEC updated: yes (§5)

- 2026-12-03 — M89b: snapshots use the definition hash's canonical JSON rules; a pipeline is hashed as its compiled definition, so canvas positions, titles and rule examples don't change the hash. Open for later milestones: the user-pack rules flag only a stage agent's `job_type` (bindings get job types from the pack source); a published id `<slug>.<key>` needs the dot allowed by the definition validator (M101); the canvas compiler writes `map.max_items` (engine default 1000, user-pack limit 200; M92); `rule:`, `compute:` and `fetch:` references are checked in PR 4 — Claude — SPEC updated: no

- 2026-12-04 — M89c: a blank engine project gets a user pack (title = project name, no slug). A draft pipeline's id is its key (the user-pack rules reject official names, and it resolves only in its own project). User-pack agent bindings get job type `user-agent.<stageId>.<agentKey>`; stages still run on `stage.run`. `GET /api/pipelines`, `…/definitions/{hash}` and `…/graph` take an optional `projectId` and return a user pack's pipelines only to that project's viewers. Canvas-mode pipelines are refused (400) until M92, and agents may name only pack tools (none until M91). A pack agent's `model` applies to stage agents; `agents:` bindings use the project's LLM settings. Stored JSON (schemas, flow configs) rejects exponents, `-0`, duplicate keys and NUL characters, so jsonb keeps the snapshot hash stable. Compiled versions are cached in size-limited LRU caches — Claude — SPEC updated: no

- 2026-12-04 — M90 backend: `POST …/pack/import` takes one zip or single files (multipart `files`). Every problem gives 400 `IMPORT_INVALID` with `problems[]`; replacing same-key components gives 409 `CONFLICT` (`reason: confirm_replace`, `replaces[]`) until resent with `?confirm=true`, then applies in one transaction. Export is deterministic (sorted entries, fixed timestamps), so export then import gives the same snapshot hash. A template's key comes from its file name; markdown and text templates live in `tevrin-pack.yaml`; an imported agent keeps the file's `prompt_version`. `source: import` creates an empty user pack, and the client then uploads. Tools import arrives with M91. `FlowCompiler` turns each flow kind into its §4.105 construct; the ensemble's fan-out stage carries an unused primary agent, because the engine requires one — Claude — SPEC updated: no

- 2026-12-04 — M91 backend: a tool's host is resolved once and every address must be public; the connection goes to the checked address (TLS keeps the URL host), with no proxy, redirects or cookies. Responses reach the model as `{status, body}` in `<tool_result trust="untrusted">`. Credential headers, secret-using headers and secret values are redacted in records, messages and test results. Run-time tools come from the pinned snapshot; secret values are read from the pack at call time (Data Protection purpose `Tevrin.Secrets.PackSecret`). An agent component's `tools` list is what it may call; a stage's YAML `tools:` still decides what the stage offers (the canvas compiler writes it in M92). Secret values ≤ 4,000 characters; only `provided_by: publisher` until PR 6. `Tools:Http:AllowPrivateNetworks` is true only in Development — Claude — SPEC updated: no

- 2026-12-04 — M90 frontend: artefact templates live at `/engine/[id]/templates`, because `/artifacts` is Project artifacts (FR-446); the builder pages sit under a "Pack builder" nav section for user packs only. Create mode is `?new=1` ("new" is a valid key). Single-file uploads on each page go through `…/pack/import`. The template sample check reuses the engine UI's JSON Schema checker (the CSP forbids `eval`). For user packs the pipeline scope fetches with `?projectId=`, so Start run, Triggers, Project artifacts and Feedback offer draft pipelines — Claude — SPEC updated: yes (§7)

- 2026-12-04 — M91 frontend: the pack secrets panel is on the Tools page, since tools use secrets. Secret values are write-only (cleared after save, never shown; Owners see the last 4). Component DTOs carry `usedBy` (pipeline keys, then `flow <key>` for agents, `agent <key>` for tools) — the same list a refused delete names — Claude — SPEC updated: yes (§7)

- 2026-12-04 — M90/M91 review: a pack secret is sent only to hosts an Owner has confirmed (the §4.122 confirmed-hosts rule applied to publisher secrets). Setting a value confirms the hosts of the tools that use it then; a tool moved to another host by a Contributor (edit or import) is refused with `SECRET_REQUIRED` until an Owner confirms the new host, so Contributors can edit and test tools without being able to send an Owner's secret to their own server. A stage may offer an agent only the tools its component lists (`DEF_USER_PACK_REFERENCE`) — Claude — SPEC updated: yes (FR-455)

- 2026-12-04 — M92 backend: the canvas compiler orders stages by the success edges (ties by position, then id) and gives each agent stage its component's model and `tools:`. A reject edge defaults to 3 iterations, and the golden file is `Engine.Tests/Fixtures/canvas-review.pipeline.yaml` (§4.106). An imported YAML opens in canvas mode only if laying it out and compiling it reproduces the same definition; otherwise it stays `yaml`. Export writes a canvas pipeline's compiled definition. Draft runs follow FR-466: a draft snapshot holds only the pipelines that compile, so a valid pipeline runs while another has errors. `canRun` means at least one valid pipeline; `canPublish` needs every pipeline valid and no missing secrets (unconfirmed hosts are listed but don't block it). No rule produces warnings yet — Claude — SPEC updated: no

- 2026-12-04 — M92 frontend: the canvas editor is pack-agnostic in `src/engine/canvas/editor/`. Keyboard path: palette buttons add a node, the inspector's "Connect to…" adds an edge, outline rows select and delete, and arrows move the selected node. Undo and redo keep 100 steps, and typing in one field counts as one step. Autosave is a PUT 800 ms after the last change, one at a time; a 409 stops it, and the unsaved document is kept after Reload. Validation runs 400 ms after a change. Positions are saved as whole numbers. New pipelines default to Canvas, with YAML on request, and the UI doesn't convert between modes — Claude — SPEC updated: no

- 2026-12-04 — M92 review: pipeline create, update and validate accept at most 1 MB (500 KB of YAML grows when sent as a JSON string); YAML is capped at 500 KB; validate is rate-limited per user (`Auth:RateLimits:PipelineValidatePerMinute`, 120). §4.106 now states the trigger, approval-mode, validator-binding and reject-cap defaults the golden file shows. A canvas pipeline that doesn't compile exports as `pipelines/<key>.canvas.json` and imports back in canvas mode. Publishing (PR 6) must use `UserPackCompilation.CanPublish` — Claude — SPEC updated: yes (§4.106)

- 2026-12-04 — Preview domains changed (Ben): `web` `tevrin.benfielder.com` (was `aide.benfielder.com`), `auth` `auth.tevrin.benfielder.com`, `consumer-api` `api.tevrin.benfielder.com`. Production is unchanged. The web move is batched with M99's DNS work (D-1.0.0-55, assumed timing); until then preview stays on `aide.benfielder.com`, and the repo's operations docs keep naming it — Ben — SPEC updated: yes (§9.5, §10 D-1.0.0-43 and D-1.0.0-55, §12 M99)

- 2026-12-05 — M93a: formulas evaluate over `FormulaValue` (decimal numbers that keep their written scale; maps keep key order). Beyond §4.117's limits there is a tree-height cap (256) and a work budget (10M characters or items), `range` ≤ 10,000, and `matches` uses the non-backtracking engine (500-character pattern, 100 ms). A wrong argument count is `FORMULA_SYNTAX`; text functions read `null` as empty text, as the packs' readers do. `FORMULA_SYNTAX` and `FORMULA_UNKNOWN_NAME` are save-time diagnostics; `FORMULA_EVAL` and `FORMULA_LIMIT` are stage errors. The packs' text helpers (number reader, normaliser, window exception) are now catalogue code, `FormulaText`, tested with the packs' own text tests; the packs still use their copies until M96/M97 — Claude — SPEC updated: yes (§4.117)

- 2026-12-05 — M93b: compiled guards and handlers declare inputs on their reference (`{ guard, inputs }`, `handler: { name, inputs }`) and read them as `DeclaredInputsFact`; a missing required input is `SOURCE_ARTIFACT_MISSING`, a wrong place is `DEF_RULE_INPUT`. `InputResolver` reuses the runs, aggregate and artefact readers (`RunArtifactReads`, now shared with `PackInputsSource`). Canonical JSON omits `inputs`, and a test pins all 8 official definition hashes. FR-521's per-pack counters (evaluations, findings, limit hits) come with M94, where rules first run — Claude — SPEC updated: yes (§4.120)

- 2026-12-05 — M94a: check rules live in `Tevrin.Engine.Domain/Rules` (`RuleParser`, `RuleValidation.Validate`/`Test`, `CheckRuleEvaluator` with a per-formula trace, `CheckKinds.All` for the FR-520 catalogue). Official packs register rule files with `IPackRegistry.AddRule`; a user pack's rules come from its snapshot. Veto and disagreement findings are attributed to the rule key; `numbers_grounded`'s `skip_windows` applies to the text and `{value}` is the number as written. Compute and fetch rules are `DEF_PARSE` until M95. Counters: meter `Tevrin.Engine.Rules` (`evaluations`, `findings`, `limit_hits`, tagged by pack; user packs tagged `user`). A rule missing at run time is `DEFINITION_UNAVAILABLE` — Claude — SPEC updated: yes (§4.119)

- 2026-12-05 — M94b: rules are a pack component at `/api/engine-projects/{id}/pack/rules` (same permissions, conflicts and usage as the others; a rule named by a YAML pipeline can't be deleted). A definition problem is 400 `VALIDATION` under its field; a failing example is saved and shows as a `RULE_EXAMPLE_FAILED` diagnostic, which makes the pack not runnable (draft run 409 `PACK_INVALID`) and not publishable. Snapshots carry rules without their examples. The tester (`POST …/rules/{key}/test`, Contributor+) accepts an unsaved definition, cuts trace values over 16 KB, and is limited by `Auth:RateLimits:RuleTestPerMinute` (default 60, my choice). `GET /api/rules/catalogue` serves any signed-in user. `docs/reference/rules.md` is generated from the catalogue; `RulesReferenceDocTests` fails when it is stale — regenerate with `UPDATE_RULES_DOC=1` on the engine tests. The publish endpoint arrives in PR 6, so FR-514's publish case is tested through `canPublish` — Claude

- 2026-12-05 — M94c: the Rules page edits a rule's definition as JSON with catalogue completion and help (the frontend has no YAML library and §7 doesn't require one); YAML authors upload `.rule.yaml`, and export writes YAML. A stored definition is laid out in the export's key order, not the database's. The canvas can't hold rule references yet (`CanvasDocumentReader` takes agents only for validators and vetoes), so an agent node lists the pack's check rules read-only, linked to their pages, with a note to name them in YAML mode — Claude

- 2026-12-05 — M95a: a `compute` rule has `inputs`, `let`, `output { format, value }`, `fail_when`, `wait_when` and `outcomes`; a `fetch` rule has `inputs`, `base`, up to 3 `requests` (`path` with `{params}`, headers, `not_found`), `shape` and, in official packs, `error_codes`. Stored with `let`, `output.value` and `shape` as ordered lists (D-1.0.0-56). A rule stage runs in the handler slot, keyed by stage, so one rule can serve several stages. Fetch: addresses checked and pinned before connecting, 10 s a try, 2 retries on timeout or 5xx, 2 MB; `FETCH_NOT_FOUND` / `FETCH_UNAVAILABLE` (new codes), mapped through `error_codes`. Official secrets: `Packs:Official:<packId>:Secrets:<NAME>`, then the old `MarketData:*` setting (an `ASSET_BASE_URL` that isn't the paper API counts as unset; an unset official secret maps to `error_codes.unavailable`). Data-source secrets count as uses like tools' (hosts, list, readiness) and are masked in artefacts, run log and tester. The tester's real fetch shares the tool tester's rate limit and writes `PACK_RULE_TESTED` — Claude — SPEC updated: yes (§4.120, D-1.0.0-54)

- 2026-12-06 — M95b: the canvas holds rules. An agent node's `validators` and `veto` entries are an agent key or `{ rule }`, and `requires` holds `{ rule }`; new `compute` and `fetch` nodes name a rule. The inspector's pickers replace M94's read-only list; the palette adds "Add Compute node" and "Add Data source node". Rule entries the compiler can't use are `DEF_PARSE` and don't count as uses. Still YAML-only: rules in follow-ups, `map`/`reduce`, `stop` and `disagreement`, and a compute or fetch stage with no `inputs:` whose rule reads artefacts — Claude — SPEC updated: yes (§4.106)

- 2026-12-06 — M96a, FR-519: an official pack declares aliases (`EmbeddedPack.Aliases` / `IPackRegistry.AddAlias`); `RuleAliases.Apply` rewrites a stored definition's old guard and handler names to `{ rule }` / `compute:` / `fetch:`, and the resolver applies it, so 0.9.0 runs pinned to the old hash keep running. An aliased rule's findings keep the old name as their prefix (`careers.fit-threshold: F1: …`). Careers outcomes (§4.121): **converted** master-cv-valid, fit-evidence, fit-threshold (check), fit-score, track (compute); **stayed compiled** duplicate-posting (`from_runs` has no run id or start time and leaves out active runs, which the tie-break needs), cv-traceability and letter-traceability (findings quote numbers as written, e.g. "45%", and splitting L1–L4 would change their order), digest-stats (exact time ordering and decimal rounding), render-application (Stay). `job-application` is now version 2 with a new hash; the 0.9.0 definition is kept as a test fixture. Tests that would fail for the items kept compiled (FR-518): duplicate-posting — `FR382_worked_example_vetoes_the_second_posting_naming_the_first_run`, `FR382_every_non_cancelled_run_counts`, `FR382_the_window_is_180_days_before_this_run_and_later_runs_do_not_count`; cv-traceability — `FR384_T5_numbers_must_come_from_the_sources_texts_and_metrics`, `FR384_worked_example_attempt_1_is_rejected_by_T3_and_T5`, `FR384_numbers_drop_thousands_separators_ignore_symbols_and_suffixes_and_count_years`; letter-traceability — `FR386_L1_numbers_come_from_cited_master_cv_sources`, `FR386_guard_checks_the_stage_output` (order); digest-stats — `FR390_worked_example_digest_stats_equal_the_expected_json`, `FR390_the_seeded_records_give_the_expected_digest_stats`. Revised 2026-12-06 under D-1.0.0-58: fit-evidence is back to compiled code, because a reachable input differs — when `fit_assessment` isn't valid JSON, the rule's finding ended `is not valid JSON.` where 0.9.0 adds the parser's message, which a formula can't produce. So careers converts 4 items (master-cv-valid, fit-threshold, fit-score, track) and keeps 6 compiled. fit-score keeps 0.9.0's missing-artefact messages through `fail_when`. Aliases are checked when the registry loads: an alias to a rule the pack lacks is `DEF_PARSE`, and an old name still compiled is `DEF_DUPLICATE_ID` — Claude

- 2026-12-06 — M96b, studio outcomes (§4.121): **converted** brief-limits (check rule; its N0 total is written with thousands separators, checked against the 0.9.0 text); **stayed compiled** package-rules (converted, then restored: P3's case-insensitive match lower-cases with the invariant culture, where 0.9.0 used ordinal ignore-case, so a Greek final sigma or the Kelvin sign gives a different finding on valid text; and its `numbers_grounded` sources could exceed the step budget for a packager citing hundreds of unknown fact ids), research-grounding (its findings run fact by fact, but quoting numbers as written needs a separate `numbers_grounded` check, which groups findings by check — `FR401_R2_R3`'s order would break), script-traceability (one rule's formulas share the 100,000-step budget, so a script over about 1,400 lines would fail with `FORMULA_LIMIT` where 0.9.0 passed; the schema allows scripts that long), repeat-topic (its V1 finding names the earlier run's id, and `from_runs` has no run id, measures from now rather than this run's start, and keeps vetoed runs), render (Stay). `content-studio` is version 2; the 0.9.0 definition is a fixture and runs through one alias (`studio.brief-limits`) — Claude

- 2026-12-06 — M97a, forecasting outcomes (§4.121): **converted** market-open (check, compared to the second), combine (compute over `aggregate`, 0.9.0's failure messages via `fail_when`), spread (check, 0.9.0's 2–12 place number display); `ForecastingParityTests` compares 1,400 generated cases byte for byte with a copy of the 0.9.0 code. **Stayed compiled**: news-grounding (Convert row, D-1.0.0-58: N3 quotes numbers as written, which needs its own `numbers_grounded` check, so the fact-by-fact N1–N3 order can't be kept; no existing test fails, but a real input differs — an N3 finding on fact 1 with an N1 finding on fact 2 comes out in the wrong order, and a number with a thousands separator is quoted without it), market-snapshot (the bare-slug fallback to the event after a 404 — `FR408_FR411_an_unknown_market_fails_snapshot_with_MARKET_DATA_NOT_FOUND`, `MarketSnapshotTests.FR411_the_snapshot_reads_the_requested_market…`), market-price (no `fail_when` on a fetch for "no Yes price" — `FR415_FR396_…day_3`, `FR411_the_price_stage_reads_the_snapshot_slug_once…`), resolve (one stage can't both fetch and compute with outcomes and notes — `ResolveTests.FR415_yes_or_no…`, `FR415_a_vetoed_run_with_no_consensus…`), calibration-stats (scores reach a formula as round-trip doubles where 0.9.0 reads 15 significant digits — `FR416_the_worked_example…`). The Polymarket adapter stays. `forecast` is version 2; `forecast-calibration` is unchanged. FR-519's waiting forecast: resolve stays compiled, so a 0.9.0 run waiting on it continues under its own name; the converted stages run through aliases — Claude

- 2026-12-06 — M97b, markets outcomes (§4.121): **converted** universe (check, on the veto as `{ rule: universe }`; findings still read `markets.universe: U2: …`) and record (compute with `truncate`); `MarketsParityTests` compares 600 generated cases each byte for byte with a copy of the 0.9.0 code. **Stayed compiled**: price-snapshot (the asset and the bars come from two base URLs and a fetch rule has one `base`; it checks the symbol before any request; `vol20` is worked in doubles — `FR419_without_alpaca_keys_snapshot_fails_with_MARKET_DATA_UNAVAILABLE_and_the_configuration_message`), case-grounding (a reply that isn't JSON is reported with the parser's message, and findings come point by point where separate C1/C2 checks would group them — `MarketsParityTests.FR518_case_grounding_findings_come_point_by_point_with_numbers_as_written`), risk-limits (Convert row, D-1.0.0-58: only the non-JSON reply's parser message differs — `FR518_risk_limits_and_case_grounding_stay_compiled_because_a_reply_that_isnt_json_quotes_the_parser`), grade (one stage can't both fetch and compute, and outcomes carry no note — `GradeTests.FR426_example_records_each_return_once…`, `FR426_a_vetoed_run_with_no_decision_record_completes_its_first_check_with_no_request`). The Alpaca adapter stays. `market-research` is version 2 — Claude
- 2026-12-06 — Process slip, fixed: committing forecasting alone (46a4bf6) I filtered out paths containing "markets" ignoring case, which also dropped four forecasting files (`MarketSnapshot…`, `PolymarketMarketSource…`), so CI failed to build. The fix commit 8adbd7a then picked up the markets agent's staged deletion of `RecordHandler.cs`; 7257805 restores it in git only. From now on a partial commit is built in a clean worktree of the exact commit before it is pushed — Claude

- 2026-12-06 — M97c, coach (§4.121 Stay row): velocity-load-rules stays compiled and, from `impulse-coach` version 2 (hash `3c8a1555…`), reads the pinned athlete_profile (`version: pinned, optional: true`, so a missing profile still gives 0.9.0's "the run has no athlete_profile.") and every session_log version through FR-509; the findings are unchanged. A run pinned to version 1 has no declared inputs and reads through the host's `IVelocityInputsSource`, so the guard keeps its name and needs no alias. Known difference, accepted: FR-509 reads only intact artefacts, so a profile or log marked corrupted (or whose hash no longer matches) is skipped where 0.9.0's host read used it — that is tampered data, not an input a run produces, so it isn't a D-1.0.0-58 parity break. Follow-up: `IVelocityInputsSource` and `CoachVelocityInputsSource` can't be deleted in M98 while version-1 runs exist; removing them needs an engine feature that supplies declared inputs to a legacy guard reference — Claude

- 2026-12-06 — M98: clean-up deleted the code only the converted items used (careers `FitRules.Score`/`Band`, `FitBands`, `FitResult.ToJson`, `SearchProfile`, `JobPosting.IgnoreFitThreshold`, `MasterCv.Ids`; forecasting `MarketPrice`); the 0.9.0 copies the parity tests compare against moved into the test projects. Nothing else could go: both market data adapters still have compiled callers (no Try item passed), and coach's `IVelocityInputsSource` serves runs pinned to version 1. **Final §4.121 outcome: 10 converted** — careers master-cv-valid, fit-threshold, fit-score, track; studio brief-limits; forecasting market-open, combine, spread; markets universe, record — **and 21 compiled**: 6 Convert items kept under D-1.0.0-58 (careers fit-evidence; studio research-grounding, script-traceability, package-rules; forecasting news-grounding; markets risk-limits), all 12 Try items (each failed parity; reasons and tests in the M96–M97 entries), and the 3 Stay items. Spec fix from the review: §4.119's message limit is two limits in the code — a written template of at most 500 characters (`FORMULA_LIMIT`), and a rendered message cut at 1,000 with `…` — Claude

- 2026-12-06 — M99: §9.2 puts the pure rules of §4.103–§4.115 in `Tevrin.Platform.Domain` and has `Tevrin.Auth → Hosting & Platform`. `Tevrin.Platform` doesn't exist yet, so in M99 `Tevrin.Auth` references Hosting and Infrastructure (FR-502 allows the Infrastructure reference) and the §4.109/§4.110 scope rule (`ScopeRequestRules`) lives in the host. It moves to `Tevrin.Platform.Domain` when that project is created (M101/M102), and `FR502_auth_project_references_only_hosting_and_infrastructure` changes then. `/connect/register` is advertised in discovery and answers 401 `invalid_token` until M100 replaces it. A rate-limited request gets 429 `{"error":"rate_limited"}` with `Retry-After` (to document in `docs/reference/oauth.md`, M105). `auth` deploys only when the `preview`/`production` GitHub environment variable `AUTH_ENABLED` is `true`, so merging PR 5 before the certificates exist leaves preview unchanged — Claude

- 2026-12-06 — M99 CI fixes: discovery advertised `token_endpoint` and `jwks_uri` built from the request host; they (and `registration_endpoint`) are now built from `Auth:Issuer`, as FR-468 requires, while the endpoints still match on their paths. The token response now carries `scope` when scopes were requested (§4.110, §6) — Claude
- 2026-12-06 — M100a: the developer-app rules (`DeveloperAppRules`, `InitialAccessTokenRules`, `ClientRegistrationRules`) live in `Tevrin.Domain/Apps` until `Tevrin.Platform.Domain` exists, and the writes shared by `api` and `auth` in `Tevrin.Infrastructure/Persistence/Apps/DeveloperAppStore.cs`. An app is linked to its OpenIddict client by `client_id` (no foreign key). The 5-token limit counts unused, unexpired initial access tokens. A registration past the 20-app limit or with a duplicate name gets 400 `invalid_client_metadata`. `developer_apps.last_used_at` (5-minute resolution) and `initial_access_tokens.created_at` are additions to §5. `workflowCount` is 0 until M102. Endpoint URLs are on the app detail and initial-access-token responses. `App:AuthBaseUrl` and `App:ConsumerBaseUrl` are new `api` settings — Claude

- 2026-12-08 — M101a: a published snapshot keeps its pipeline ids as keys (compiled with `slug: null`), so the publish hash equals the draft hash and the unchanged-content `CONFLICT` works; `<slug>.<key>` is derived for the listing and in M103 (SPEC §4.105 row 3 to update). The snapshot gets `secrets: [{name, description, providedBy}]` only when the pack has secrets, so existing hashes don't change. A used secret with no value blocks publishing unless it is `consumer`. A new version must be greater than every published and withdrawn version; the unchanged check compares with the latest published one. A slug whose `pack:<slug>` scope exists is `PACK_SLUG_TAKEN`. The first publish creates the listing private and listed; PUT works before the first publish; PUT `status: withdrawn` is 400; withdraw before the first publish is 409; restore sets the listing to unlisted. Deleting an engine project with a listed or unlisted listing is 409 `CONFLICT`. Official packs: an idempotent start-up sync (advisory lock) inserts each official pack's row, public listed listing and `pack:<id>` scope; their version is the product version, read at request time (no `pack_versions` rows); admins unlist through `GET /api/admin/official-packs` and `POST …/{slug}/unlist|list`. Withdraw calls an `IPackAccessRevocation` seam that M102 fills; M103 checks versions with `PackVersionResolver` at run start — Claude — SPEC updated: not yet (M105 docs sync)

- 2026-12-08 — M101b: invite and verification emails go out from background jobs (`email_verification`, `pack_invite_notice`); the verification token is made inside the job, so the plain token is never stored; its link is the web page `/verify-email#token=` (D-1.0.0-61). `POST …/pack/invites` takes `{emails: []}` and returns the list; addresses are stored trimmed as typed; a notice goes only to new addresses, and only once the pack has a slug. `POST /api/auth/verify-email` is 202, or 409 `CONFLICT` when already verified or SMTP isn't configured (`AuthProvidersDto.emailVerification` tells the UI); confirm is anonymous, 204, 404 for an unknown token, 410 `LINK_USED`/`LINK_EXPIRED` (approval links keep `LINK_USED` → 409). Admins verify through `POST /api/admin/users/{id}/verify-email` (browser session). Invite audit events have no project, so Viewers don't see invited addresses. A user pack with no published version is hidden from the marketplace; official packs' detail lists no hosts (they reach market data through host adapters). Browse narrows candidates in SQL and decides visibility with the one §4.108 function in memory. New settings: `Auth:RateLimits:MarketplaceSearchPerMinute` (120), `VerifyEmailPerMinute` (3), `VerifyEmailConfirmPerMinute` (10, per IP) — Claude — SPEC updated: not yet (M105 docs sync)

## Manual checks (Ben)

- PR 5, after the merge: set the GitHub environment variable `AUTH_ENABLED=true` on `preview`, run Deploy for `preview`, and check its job summary (auth deployed between api and web, the discovery `issuer` smoke test). Then the same for `production` when you choose.
- Production `api`: `railway variable set App__AuthBaseUrl=https://auth.tevrin.dev App__ConsumerBaseUrl=https://api.tevrin.dev --service api --environment production --skip-deploys` (preview's were set to the production URLs by mistake; Claude corrected preview on 2026-12-06).
- Preview `web` move to `tevrin.benfielder.com` (D-1.0.0-55, `deploy/railway/README.md` step 9): `App__PublicBaseUrl` and `RAILWAY_WEB_URL` on preview are still `https://aide.benfielder.com`.
- Register an app at `/apps/new` on preview, request a token with the snippet on its page, and register a second app through `/connect/register` with an initial access token (the E2E spec for this is a follow-up).
- The first preview deploy after PR 1 merges: check the reusable deploy workflow runs as before (drift check, api then web, smoke test); the first production release after it: check the approval prompt appears.
- Docker Desktop redeploy and smoke test after PR 1 (no behaviour change expected; `web` footer shows 1.0.0).
- After PR 2 on preview: an SDLC project with coach or careers runs shows the moved-runs notice and its runs appear under the new engine project (§4.102); create an engine project from each official pack; start a run, decide a gate from `/gates` and from the run page; check the run graph in a real browser (fan-out lanes aligned, dark theme, Graph/List toggle, keyboard on the list); `/engine` pages send `X-Robots-Tag: noindex`.
- Docker Desktop redeploy and smoke test after PR 2 (the M86 migration and the start-up move run on the local database).
- After PR 3 on preview: create a blank engine project; add an agent, a json template, a flow and a tool with a secret; build a canvas pipeline by mouse (drag from the palette, connect nodes; jsdom can't test these) and with the keyboard only; start a draft run and check its graph; edit a prompt, start a second run and confirm the first kept the old prompt; export the pack, import it into another blank project; point a tool at another host as a Contributor and check the test call says SECRET_REQUIRED until an Owner confirms the host.
- Docker Desktop redeploy and smoke test after PR 3 (migrations M89UserPacks and M91PackSecretHosts).
