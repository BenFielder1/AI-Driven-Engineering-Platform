# What CI checks, and the usual fix

`.github/workflows/ci.yml` runs on pushes to `main`, `build/**` and `release/**`, and on PRs, except for commits that touch only `*.md`, `docs/**` or `.claude/**`. `.github/workflows/docs.yml` builds the docs site separately. Re-read the workflow if a step below has moved; this list is a map, not the source of truth.

## Jobs

| Job | Time limit | What fails it |
| --- | --- | --- |
| Backend (build, contract, EF drift, test, format) | 25 min | the freeze checks below, `dotnet build -warnaserror`, a stale `openapi/api.json`, pending EF model changes, unit tests, `dotnet format` |
| Backend integration (`<shard>`) | 35 min job, 30 min step | Testcontainers integration tests, split by namespace: `auth-connections-notifications`, `agents-github-deployments`, `characterisation`, `pipelines-stages`, `projects`, `releases-gitlab-bitbucket`, `rest` (every namespace not named elsewhere) |
| Frontend (client, typecheck, lint, test, Next.js build) | 25 min | a stale generated client, the guide signature check, the sample consumer app, typecheck, lint, Vitest, `next build`, the JS budgets |
| Manifests | 10 min | the Kustomize render and kubeconform of both overlays |
| Shell scripts | 5 min | `bash -n`/`sh -n`, the version check, the file-size ratchet, the self-tests of the rename checks, leftover `aide` names, shellcheck |
| Railway IaC + workflows | 10 min | typecheck of `.railway/railway.ts`, actionlint |
| Image build (`<image>`) | 20 min | Docker build and the container smokes (web, api, auth mode, consumer mode) |
| E2E (`core`, `flows`, `a11y`) | 45 min | Playwright on Chromium against the API and auth hosts started in the job |

## Checks that surprise people

| Check | Script | Usual cause → fix |
| --- | --- | --- |
| Contract up to date | `scripts/ci/check-generated.sh contract` | an endpoint, DTO or XML doc changed and `api.json` wasn't regenerated → `dotnet build src/Tevrin.Api` (and `src/Tevrin.ConsumerApi`, then `node scripts/gen-consumer-api-docs.mjs` for `docs/reference/consumer-api.md`), commit the result |
| Client up to date | `check-generated.sh client` | `api.json` changed without `npm --prefix frontend run gen:api` → run it, commit `src/api/generated/` |
| EF model has no pending changes | `dotnet ef migrations has-pending-model-changes` | an entity or configuration changed without a migration → `dotnet ef migrations add M<n><Name>` |
| File-size ratchet (FR-436) | `check-file-size.sh` | a `.cs`/`.ts`/`.tsx` file passed 600 lines, or an allowlisted file grew → split it by responsibility; the allowlist only shrinks. If a listed file dropped to 600 or fewer, remove its line. `--print` lists the files over the limit |
| Release version consistent (FR-229) | `check-version.sh` | `Directory.Build.props`, `package.json` + lock and the newest changelog entry disagree → bump all three (`npm install` in `frontend` refreshes the lock) |
| No leftover aide names (FR-329) | `check-aide-names.py` | a new `aide`/`Aide` identifier → rename it; a deliberate one goes in `scripts/ci/aide-allowlist.txt` |
| Snapshots and golden prompts frozen (FR-261, FR-328) | `check-snapshots-frozen.sh`, `check-snapshots-rebaseline.sh` | SDLC behaviour or a prompt changed → **fix the code.** See the `characterisation-snapshot` skill |
| Baseline migration equals 1.0.0 (FR-578) | `check-migration-baseline.sh` (job `migration-baseline`) | the baseline's schema or seeded rows differ from the 1.0.0 migrations' → fix the baseline (the diff names the table); a deliberate schema change is a new migration, never an edit to the baseline |
| First-load JS budgets | `check-js-budget.mjs` | `/` over 200 KB or `/demo` over 250 KB gzipped → keep heavy imports (`@xyflow/react`, Radix) off the marketing routes, lazy-load |
| Guide signature snippets (FR-503) | `check-guide-signature.mjs` | the webhook verifier snippets in `docs/guides/integrate-a-workflow.md` changed → keep them matching the test vector |

Docs workflow only (`docs.yml`, runs on docs changes): Jekyll with `--strict-front-matter`, `check-docs-links.rb` (internal links and `#anchors`), `check-docs-terms.mjs` (retired terms outside the frozen folders, history and upgrading pages; deliberate mentions in `scripts/ci/docs-terms-allow.txt`).

## Time limits

Several past fixes were jobs outgrowing their limits, not failing tests:
- the frontend job went from 15 to 25 minutes when the Vitest suite reached 246 files (M115)
- integration namespaces got their own shards when the `rest` shard passed its 22-minute step limit (`projects` in M102, `releases-gitlab-bitbucket` in M101, `pipelines-stages` in 0.8.0 M69)

A `cancelled` job that was still passing when it stopped needs a longer limit or a new shard (`stack-ci-engineer`), not a code fix. Check how many tests had passed and whether any failed before deciding. A new integration test namespace runs in `rest` until it gets its own shard.

## Flaky patterns seen before

- waiting on containers: image smokes wait for Postgres over TCP, past the image's first-start restart
- order-dependent assertions: compare queued jobs in attempt order
- focus checks after a dialog closes: wait for the dialog to close first

Fix the test so it waits on the real condition. Don't add sleeps.
