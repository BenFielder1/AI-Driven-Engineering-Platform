# Build progress (0.9.0)

Spec: [`SPEC.md`](SPEC.md) (0.9.0; 0.1.0–0.8.0 in `docs/`) · Stack: `STACK.md` · Branch: `build/tevrin-0.9.0` · Started: 2026-11-29 · Base: 1462bec

**Gate:** GitHub Actions CI on the pushed head commit, after a static `stack-reviewer` pass (CLAUDE.md "Commit gate").
Agents never run the full gate, Docker, Testcontainers or E2E locally.

**Invariant:** the SDLC behaves as in 0.8.0. The characterisation snapshots stay frozen (`check-snapshots-frozen.sh`).

## Environment
- Packs (STACK.md): `fe-nextjs`, `be-aspnet`, `data-efcore-postgres`, `vcs-github`, `deploy-railway`, `local-docker-desktop-k8s`. All installed.
- Tools: .NET SDK 10.0.402, Node 24.14.1.
- Local: Docker Desktop Kubernetes is **manual checks only** (Ben).
- VCS CLI auth: gh yes (BenFielder1). Railway deploys run only through `.github/workflows/deploy.yml`.

## Requirements
| ID | Summary | Spec § | Layer(s) | Phase | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- |
| FR-368 | Stop reading retired `aide` names; startup fails on old-only config | 3.1, 4.85 | backend + frontend + deploy | M74 | done | c9ac65e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46268583997) |
| FR-369 | Keep readers of names in stored/external data | 3.1, 4.85 | backend | M74 | done | c9ac65e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46268583997) |
| FR-370 | Allowlist cleanup + expired-entry check | 3.1 | backend + CI | M74 | done | c9ac65e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46268583997) |
| FR-371 | Railway IaC, Upgrading to 0.9.0 page, Breaking changelog list | 3.1 | deploy + docs | M74 | done | c9ac65e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46268583997) |
| FR-372 | Project artifacts section in the engine UI | 3.2 | frontend | M75 | done | cbf9fab + f1b8093, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46280547454) |
| FR-373 | Declared outcomes in definitions (+ validator codes) | 3.2 | backend | M75 | done | cbf9fab + f1b8093, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46280547454) |
| FR-374 | Record a declared outcome (API, supersede, migration) | 3.2, 4.83 | backend + data | M75 | done | cbf9fab + f1b8093, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46280547454) |
| FR-375 | Outcomes panel | 3.2 | frontend | M75 | done | cbf9fab + f1b8093, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46280547454) |
| FR-376 | `from_runs` `with_outcomes` | 3.2 | backend | M75 | done | cbf9fab + f1b8093, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46280547454) |
| FR-377 | Guards before validator agents | 3.2 | backend | M75 | done | cbf9fab + f1b8093, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46280547454) |
| FR-378 | `Tevrin.Pack.Careers` project, host registration, architecture tests, test project | 3.3 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-379 | Careers artifacts and schemas | 3.3, 5.1 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-380 | `job-application` pipeline definition | 3.3 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-381 | `careers.master-cv-valid` guard | 3.3, 4.80 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-382 | `careers.duplicate-posting` veto | 3.3, 4.78 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-383 | Fit evidence guard, fit score handler, threshold veto | 3.3, 4.79 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-384 | `careers.cv-traceability` guard (T1–T7) | 3.3, 4.80 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-385 | Fact-checker validator agent | 3.3 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-386 | `careers.letter-traceability` guard (L1–L4) | 3.3, 4.81 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-387 | `careers.render-application` handler | 3.3, 4.82 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-388 | Review gate loop; no tools or external handlers | 3.3 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-389 | `careers.track` handler, Mark sent | 3.3 | backend | M76 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-390 | `job-digest` pipeline + `careers.digest-stats` | 3.3, 4.84 | backend | M77 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-391 | Job applications pack guide | 3.3 | docs | M77 | done | 88b8f50 + ac90d51, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570) |
| FR-392 | Version 0.9.0, changelog, guides, release docs | 3.4 | frontend + docs | M74 (bump) / M78 | in progress | build part: version 0.9.0 + changelog `date: null` (c9ac65e) |

## Phases
- [x] M74 Retire the compatibility names — FR-368–FR-371; version bump (FR-392)
  - [x] a. Version bump, changelog `date: null`, PROGRESS, CLAUDE.md "being built"
  - [x] b. Backend refusals and kept readers, allowlist + expiry check (FR-368–FR-370)
  - [x] c. Frontend storage keys and tests (FR-368)
  - [x] d. Railway IaC, upgrade page, Breaking list (FR-371) — all in c9ac65e ([CI 46268583997](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46268583997))
- [x] M75 Engine additions — FR-372–FR-377 — cbf9fab + fix f1b8093 ([CI 46280547454](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46280547454); cbf9fab's run 46278029412 failed one test, fixed in f1b8093)
- [x] M76 Careers pack: job application — FR-378–FR-389 — M76a pure core + M76b wiring in 88b8f50, CI fixes ac90d51 ([CI 46294330570](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46294330570); 88b8f50's run 46290666516 failed: image restore, fixture-cv key clash, a rejected gate re-cancelled on run failure)
- [x] M77 Careers pack: digest and docs — FR-390, FR-391 — in 88b8f50 + ac90d51 (same CI)
- [x] Audit fixes — 7e1b6e0 ([CI 46300914131](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/46300914131)): CI runs the careers tests, §8 observability, docs/spec sync
- [x] Build PR to main (code only; changelog `date: null`): [#68](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/pull/68)
- [ ] M78 Release 0.9.0 — FR-392 (on Ben's confirmation)

## Decisions
- 2026-11-29 — D-0.9.0-1: the version is 0.9.0 (Ben asked for 0.8.1; a new pack is a minor version under FR-229) — Ben — SPEC updated: yes
- 2026-11-29 — M74b: Netlify `aide:` build titles and `aide previews` hook titles on users' sites stay readable (`never`), like `aideDeploymentId` (external state) — Claude — SPEC updated: yes (§4.85)
- 2026-11-29 — M74b: `SecretScanner` no longer flags `aide_pat_` values, since they can't authenticate after FR-368. `aide_merges` input is refused by removing the enum alias from `DomainEnumJsonConverter`; stored payloads still read it through `EnumStrings` (FR-369) — Claude — SPEC updated: no
- 2026-11-29 — M74 review (minor, left as is): the test-folder allowlist entries still allow the bare word `aide` and `*_aide_*` identifiers in any test file, because tests name the kept and refused forms in many ways. One entry per file would be brittle. FR-370's expiry check and the per-name entries outside tests carry the guarantee — Claude — SPEC updated: no
- 2026-11-29 — M74 review: `SecretScanner` keeps detecting `aide_pat_` (another instance still on 0.8.x may issue live ones); detection isn't reading. This supersedes the M74b entry above — Claude — SPEC updated: no
- 2026-11-29 — M74b: `backend/entrypoint.sh` exits 1 like the API when only `AIDE_DATA_DIR` is set (FR-368 startup rule) — Claude — SPEC updated: no
- 2026-11-29 — M75: declared-outcome scores store an optional `note` (`varchar(2000)`, declared form only; free-form scores keep it null) — Claude — SPEC updated: yes (§5)
- 2026-11-29 — M75: an outcome's `target.stage` may not be a fan-out or variants stage, and its prediction artifact must be JSON; `with_outcomes` reads the current declared scores stored for each run (not that run's definition); follow-up `{{OUTCOME_SCORES}}` skips superseded scores; a concurrent declared record gives 409 `CONFLICT` — Claude — SPEC updated: no
- 2026-11-29 — M75: `PipelineArtifactVersionDto.createdBy` (`{ id, name } | null`) for the Project artifacts list (FR-372), filled on the project-artifact routes only. The diff of project-artifact versions is computed in the browser from the listed contents (no diff route) — Claude — SPEC updated: no
- 2026-11-29 — M75: veto guards get no stage-output facts (`FactBag.Empty`); careers veto guards read the run's artifacts through host-implemented inputs sources, the coach pattern, so no engine change — Claude — SPEC updated: no
- 2026-11-29 — M75 review (minor, left as is): the MSW outcomes POST mock doesn't return 401, and declared mock scores carry a null target — Claude — SPEC updated: no
- 2026-11-29 — M76a interpretations: contact checks are M2 (no name) and M3 (neither email nor phone); the duplicate veto counts only runs started before this one (ties by run id), so the first of two concurrent runs isn't vetoed; T5/L1 skip lines citing no existing source (T1/T2 already flag them); render takes the posting URL from `job_posting.url`, else `job.applyUrl`, and puts the headline under the name; `digest_stats.meanFit` is null when nothing was sent; digest applications are ordered by `sentAt`, unsent ones by run start — Claude — SPEC updated: no
- 2026-11-29 — D-0.9.0-13, D-0.9.0-14: `cv-fact-checker` and `letter-fact-checker` share the `careers.fact-checker` prompt; top-level handler stages store their output (engine gap); L3 narrowed to applying phrases; T7 certifications compare name, issuer, date — Claude — SPEC updated: yes (FR-380, FR-385, §4.80, §4.81, §10)
- 2026-11-29 — M76 frontend: when exactly one declared input has no version yet, the Submit input button and dialog take that input's title (careers `submission` is titled "Mark sent", so FR-389's "Mark sent" needs no careers code); the coach's button now reads "Session log". `sentAt` renders as a text field (the form gives a date control only to `format: date`); its `if`/`then` requirement is checked by the server — Claude — SPEC updated: no
- 2026-11-29 — M76 CI fixes: fixture-cv's project-scope key is now `fixture_cv_master` (project-scope keys are project-wide, so it clashed with careers' JSON `master_cv`; a test now registers every pack and fixture together). Engine fix: a gate reject that fails the run no longer re-cancels the gate it just rejected (`EngineRunMoves.CancelPendingAsync` skips gates decided in the same save) — Claude — SPEC updated: no
- 2026-11-29 — M76 fix review (minor, left as is): no engine-level test of `CancelPendingAsync` cancelling other pending gates when a reject fails the run (run cancel and rollback cover it in integration tests); the frontend mock DTO for fixture-cv still says `master_cv` (mock only) — Claude — SPEC updated: no
- 2026-11-29 — Audit (before the build PR): CI now runs `Tevrin.Pack.Careers.Tests`; CLAUDE.md/STACK.md list the careers pack; §8 observability added (`tevrin.guard_findings`, `tevrin.validator_findings`, `tevrin.veto`, `tevrin.veto_findings`, `tevrin.metric`, veto and declared-outcome log lines; ids and counts only, the log lines have no tests as the codebase has no log-assertion pattern); spec drifts synced (§4.78 earlier runs only, §6 409s, §7 empty-state copy, D-0.9.0-15 one Breaking highlight) — Claude — SPEC updated: yes

## Manual checks (Ben)
- Q4: neither Railway environment sets only `ConnectionStrings__Aide` before the 0.9.0 production deploy.
- Recreate API tokens after the deploy (old `aide_pat_` tokens stop working).
- A job-application run from the UI and from a signed webhook, through review, mark sent and an outcome; a digest schedule fire.
- Docker Desktop redeploy and smoke test.
