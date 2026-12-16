---
name: ci-gate-loop
description: "Use for every Tevrin phase or fix once code is ready to commit: static review with stack-reviewer, the commit on a build or release branch, finding and watching the GitHub Actions CI run, reading failures, routing fixes to the owning agent, repeating until the head commit is green, and recording the result in PROGRESS.md. Replaces any local gate, local test run or local deploy step in orchestrate-stack, build-from-spec or stack-reviewer."
---

# CI gate loop

This machine can't run Docker Desktop, Testcontainers or Playwright alongside the build, so **the gate is GitHub Actions CI, never a local run.** This skill is the one procedure for getting a change through it. Where `orchestrate-stack` (§5 "Done when: <gate commands>", §7 steps 1 and 5), `build-from-spec` or `stack-reviewer` say to run gates, tests or a local deploy, follow this skill instead (CLAUDE.md, "Commit gate").

A phase or fix is **done only when CI is green on the pushed head commit** and PROGRESS.md records the run.

## 0. Never run locally

- the full `dotnet test` (integration tests start PostgreSQL in Docker)
- Playwright (`npm run test:e2e`)
- `docker build`, `docker compose`, `deploy-local.sh`, `smoke.sh` against a local cluster
- the whole gate command from CLAUDE.md

**Allowed locally**, one at a time:
- producing committed files: `dotnet build src/Tevrin.Api` (regenerates `openapi/api.json`), `dotnet build src/Tevrin.ConsumerApi` (`openapi/consumer-api.json`), `npm --prefix frontend run gen:api`, `dotnet ef migrations add <Name> --project src/Tevrin.Infrastructure --startup-project src/Tevrin.Api`, `node scripts/gen-consumer-api-docs.mjs`
- quick checks on the touched layer: `npm run typecheck`, `npm run lint`, one Vitest file (`npx vitest run <file>`), `dotnet build` of one project, `dotnet format --verify-no-changes --include <files>`, one of the cheap `scripts/ci/check-*.sh|mjs` scripts (see [reference.md](reference.md))

If CI can't run (no `gh` auth, an Actions outage), **stop and tell Ben.** Don't fall back to running the gate locally.

## 1. Review first

Launch `stack-core:stack-reviewer` on the diff before committing. Its brief must say:

```
Review statically: read the code, tests, contract and config. Do NOT run the gate, tests, Docker or deploys
(CLAUDE.md "Commit gate"); CI runs them after the push.
Diff: git diff <base-sha>..HEAD plus the working tree   Branch: <branch>
Requirements: FR-…, D-…   Spec sections: §…   Packs: fe-nextjs, be-aspnet, data-efcore-postgres (whichever are touched)
Check also: the CLAUDE.md "Rules that must not be broken", tests named after the requirement IDs, the 600-line file-size
limit (scripts/ci/check-file-size.sh), generated files regenerated not hand-edited, and anything in reference.md's
"What CI checks" that this diff could trip.
Report ranked findings: Critical / Major / Minor, each with file:line and the failure it causes.
```

Send each Critical and Major finding to the agent that owns that code (table in §5), then review the fix diff the same way. Fix or record Minor findings; PROGRESS.md lists the counts either way.

## 2. Commit

1. **Check the index before committing.** Agents may have staged `git mv` or other entries that aren't part of this change. Run `git status --short` and `git diff --cached --stat`. To commit only your paths, use `git commit -- <paths>`.
2. Branch: the current `build/tevrin-<x.y.z>[-<part>]` or `release/<x.y.z>` branch. **Never commit on or push to `main`**, never force-push, never amend a pushed commit.
3. Message: `phase M<n>: <summary> (<IDs>)` or `fix: <summary> (<IDs>)`. Use `fix: CI — <summary>` for a fix to CI itself. End with the attribution line from the session's system reminder, if there is one.
4. `git push origin <branch>` (pushing build and release branches is standing permission).

## 3. Find the run and wait

```bash
sha=$(git rev-parse HEAD)
gh run list --branch <branch> --commit "$sha" --workflow ci.yml --json databaseId,status,conclusion,name
```

The run can take a few seconds to appear after the push; retry the list once or twice, not in a loop.

**Docs-only commits get no run.** CI ignores pushes that touch only `*.md`, `docs/**` or `.claude/**`. For those, the latest code commit's run counts.

Wait in the **background**: run `gh run watch <id> --exit-status` with the Bash tool's `run_in_background: true` and carry on (or end the turn). You're notified when it exits. Don't poll, and don't sleep in the foreground. A full run takes about 30–45 minutes (integration shards and E2E are the slowest).

## 4. Read a failure

```bash
gh run view <id> --json jobs --jq '.jobs[] | select(.conclusion != "success") | {name, conclusion, steps: [.steps[] | select(.conclusion == "failure") | .name]}'
gh run view <id> --log-failed | tail -200
gh run download <id> -n backend-integration-<shard>    # TRX results; also characterisation/*.json when a snapshot differs
gh run download <id> -n e2e-report-<suite>             # core | flows | a11y: Playwright report and traces
gh run download <id> -n backend-test-results           # unit test results
```

`cancelled` usually means a job hit its `timeout-minutes`, not a test failure: check how far it got before deciding (see reference.md, "Time limits").

## 5. Fix and repeat

Route each failure to its owner, with the failing step, the log excerpt and the requirement IDs:

| Failure in | Owner |
| --- | --- |
| backend build, unit or integration tests, format, contract | `stack-core:stack-backend-engineer` |
| EF model drift, migrations, seed | `stack-core:stack-data-engineer` |
| frontend typecheck, lint, Vitest, Next build, JS budget, client freshness | `stack-core:stack-frontend-engineer` |
| E2E (Playwright) | `stack-core:stack-qa-engineer` first, to say whether it's the app or the test, then the layer owner |
| workflows, shellcheck, actionlint, shard layout, timeouts, `scripts/ci/*` | `stack-core:stack-ci-engineer` |
| images, manifests, Railway IaC | `stack-core:stack-deploy-engineer` |
| characterisation snapshot or golden prompt differs | stop: load the `characterisation-snapshot` skill |

Then review the fix diff (§1), commit a **new** commit (`fix: …`), push, and wait again (§3). Repeat until the head commit's run is green. Don't retry a red run hoping it passes; if you believe a failure is flaky, say why and rerun once with `gh run rerun <id> --failed`.

## 6. Record it

When the head commit is green, update the root `PROGRESS.md` (the version being built):

- **Requirements table:** the row's Status `done` and Evidence `<short sha>, [CI](<run url>)`.
- **Phases list:** tick the milestone and end its line with what the review found and the run, in the house form:
  `Reviewed: 0 Critical, 2 Major (<what>), 3 Minor (<what>) — fixed. CI green on <short sha>: [run <id>](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/<id>)`
  Say what the fix commits were if the green run isn't on the phase commit ("CI green on dd6ee707 (a `fix:` for …)"). Say what wasn't run locally ("Not run locally: Jekyll and html-proofer").
- **Decisions:** any decision made while building, as a dated line, and in SPEC §10 (load `spec-amend`).
- **Manual checks (Ben):** anything that needs Docker Desktop, three browsers, preview or production by hand: the redeploy and smoke after a migration, a visual check, a Railway variable to set. Say *when* to do it ("after PR 10 on preview", "just before PR 8 merges").

Commit it as `docs: M<n> progress — CI green on <short sha>` and push. That commit is docs-only, so it gets no CI run of its own.

## Done when

- `stack-reviewer` has no open Critical or Major findings on the final diff
- `gh run list --branch <branch> --limit 1` shows the head code commit's CI run `success`
- PROGRESS.md has the run URL, and Manual checks lists what agents couldn't verify
