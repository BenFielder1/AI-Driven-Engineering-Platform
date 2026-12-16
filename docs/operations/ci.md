---
title: CI and the commit gate
parent: Operations
nav_order: 4
---

# CI and the commit gate

GitHub Actions (`.github/workflows/ci.yml`) runs on pull requests, pushes to `main` and `build/**`, and manual dispatch. Changes only to `docs/**`, `.claude/**` or `*.md` are skipped. The docs site has its own workflow, `.github/workflows/docs.yml`. It checks the docs for retired terms (`scripts/ci/check-docs-terms.mjs`, FR-550), builds the site, checks its internal links, and publishes it to GitHub Pages.

| Job | Checks |
| --- | --- |
| backend | Release build with warnings as errors, `openapi/api.json` up to date, no pending EF model changes, tests (Testcontainers), `dotnet format` |
| backend-integration | Integration tests (Testcontainers), sharded |
| migration-baseline | The 1.1.0 baseline migration (SPEC §4.128) builds the same database as the 1.0.0 migrations: `check-migration-baseline.sh` migrates one PostgreSQL 18 database from a worktree of the `1.0.0` tag and one with the baseline, then compares normalised `pg_dump --schema-only` output, every row and the history. A difference fails and names the table |
| frontend | Client regenerated and unchanged, typecheck, lint, tests, build |
| manifests | `validate-manifests.sh`: Kustomize render plus kubeconform for both overlays (`local`, `local-e2e`) |
| scripts | `bash -n` on the shell scripts, shellcheck at error severity, the release version check, and the file-size ratchet (`check-file-size.sh`: `.cs`, `.ts` and `.tsx` files stay at or under 600 lines, or under their count in `scripts/ci/file-size-allowlist.txt`, which only shrinks), and the self-test of the baseline comparison (`check-migration-baseline.test.sh`) |
| railway-workflows | Typecheck of `.railway`, actionlint on the workflows |
| images | `api` and `web` images build (no push). The `api` image is also started as the auth host, which must refuse to start without certificates or a web client secret and then pass `smoke-auth.sh` (health, discovery, the code and client credentials grants with `S256` only, JWKS), and as the consumer host |
| e2e | Three shards on `chromium` against the API and the auth host (E2E mode: Fake LLM, Fake deployments, Local Git with a seeded import repo; `Testing__SignInSeam=true`) and the Next.js server. `auth` runs in Development on port 5081 on the same database, because the web app signs in only through it. Specs sign in through the test-only seam, and one spec uses the `auth` pages: `core` specs, `flows` specs (versions, import, preset), and `a11y` |

On deploy, `deploy.yml` also refuses to deploy an environment whose `AUTH_ENABLED` isn't `true`, and `smoke-remote.sh` signs in through the `auth` pages before its signed-in checks.

CI uses no secrets and no real LLM, Git host, deployment platform or database access. The Firefox, WebKit and Edge projects and the perf scripts run locally or against Kubernetes. The E2E shards.

## The commit gate

The gate is what CI runs:

```bash
(cd backend && dotnet build -warnaserror && dotnet test && dotnet format --verify-no-changes) && (cd frontend && npm run typecheck && npm run lint && npm test && npm run build) && ./deploy/scripts/validate-manifests.sh
```

Agents don't run it locally. Docker, Testcontainers and E2E need more memory than a development machine may have. Instead, for every phase or fix:

1. Review the diff statically (no tests, Docker or deploys).
2. Run only the commands that produce committed files, or a single quick check on the touched layer.
3. Commit and push to the build branch. Never push to `main`, never force-push.
4. Wait for CI on that commit with `gh run watch`, and read failures with `gh run view <id> --log-failed`.
5. Fix and repeat until the head commit's run is green. CI skips documentation-only commits, so the latest code commit's run counts.
6. List anything that needs a manual Docker Desktop check for the owner to run.

On a machine with enough memory you can still run the gate yourself.
