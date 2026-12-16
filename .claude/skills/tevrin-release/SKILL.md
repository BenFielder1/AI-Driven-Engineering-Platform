---
name: tevrin-release
description: "Use to start a new Tevrin version (version bump in the three places, root SPEC.md and PROGRESS.md, build branch), to open a version's build PR, to prepare its release PR (changelog date, SPEC/PROGRESS moved to docs/<x.y.z>/, frozen-folder config, history page, Versions row), or to tag x.y.z, publish the GitHub release and watch the production deploy. Has hard stops for Ben's confirmation."
---

# Tevrin versions: start, build PR, release PR, tag and release

A version goes through four stages. Each has a **hard stop** where Ben decides. Never skip one, and never take a later stage's step early.

| Stage | Branch | Ends with | Hard stop before the next |
| --- | --- | --- | --- |
| A. Start | `build/tevrin-<x.y.z>[-<part>]` | first milestone green on CI | none |
| B. Build PR(s) | same | Ben merges; `preview` deploys | **Ben confirms the version is ready** after testing on preview |
| C. Release PR | `release/<x.y.z>` | Ben merges | **Ben confirms the version `x.y.z` and the commit to tag** |
| D. Tag and release | none (tag on `main`) | production deploy reported | Ben approves the `production` environment in GitHub |

Version numbers are semver `x.y.z` with no `v` (FR-229). A feature version raises the minor (next: 1.1.0); a fix-only release raises the patch. Every commit in A–C goes through the `ci-gate-loop` skill.

---

## A. Start a version

1. Branch from the newest `main`: `git fetch origin && git switch -c build/tevrin-<x.y.z> origin/main` (or `build/tevrin-<x.y.z>-<part>` when SPEC §12 splits the version into several PRs).
2. **Spec.** Write the root `SPEC.md` with `stack-core:write-spec` if there isn't one yet, following the house conventions in the `spec-amend` skill: requirement IDs continue from the last released spec's highest FR (1.0.0 ended at FR-575, so 1.1.0 starts at FR-576), decisions are `D-<x.y.z>-n`, questions are `Q<n>`. Section 3.0 lists earlier requirements the version amends. §12 lists the PRs and milestones (milestone numbers continue too: 1.0.0 ended at M117).
3. **PROGRESS.md** at the root, shaped like `docs/1.0.0/PROGRESS.md`: title `# Build progress (<x.y.z>)`, then a header line (Spec, Stack, Branch with its PR and milestones and the `main` SHA it started from, Started date, Base SHA), the Gate paragraph (CI on the pushed head commit after a static `stack-reviewer` pass), then `## Environment`, `## Requirements` (table `ID | Summary | Spec § | Layer(s) | Phase | Status | Evidence`), `## Phases`, `## Decisions`, `## Manual checks (Ben)`.
4. **Version, in all three places** (`scripts/ci/check-version.sh` fails CI otherwise):
   - `<Version>` in `backend/Directory.Build.props`
   - `"version"` in `frontend/package.json`, then `npm --prefix frontend install --package-lock-only` so both lock versions follow
   - a new **first** entry in `frontend/src/features/marketing/content/changelog.ts`: `version: '<x.y.z>'`, `date: null`, a title, highlights (start with one per planned area; mark breaking changes `Breaking: …`), `asAide: false`, `specHref: docsUrl('history/<x.y.z>/')`
   Then `bash scripts/ci/check-version.sh` (no argument) must pass.
5. **CLAUDE.md and STACK.md** say the version is being built: the "SPEC.md is the source of truth" paragraph points at the root `SPEC.md`, and STACK.md gets a `## <x.y.z> (in progress)` section if the version changes the stack.
6. Optionally `docs/operations/upgrading-to-<x.y.z>.md` if operators will need steps.
7. Commit as `phase M<n>: start <x.y.z> — <what> (FR-<first>, …)`, push, and run the `ci-gate-loop`.

## B. Build PR

When every milestone of the PR is green on CI (PROGRESS.md shows it):

- The PR contains **code only**: the version bump, the changelog entry still with `date: null`, **no** history page, and SPEC.md and PROGRESS.md **still at the root**.
- Open it with `gh pr create --base main --head <branch> --title "<x.y.z>: <PR name>" --body-file <file>`. The body lists the milestones and requirement IDs, links the green CI run, and copies the PR's "Manual checks (Ben)" items. End it with the PR attribution line from the system reminder.
- Record `- [x] Build PR <n> to main: [#<num>](<url>), from main <sha>` in PROGRESS.md (docs-only commit).
- **Ben merges it.** Agents never merge. After the merge, CI on `main` deploys `preview`.
- If SPEC §12 has more PRs, the next one starts on a new branch from `main` after this one merges.

**Hard stop:** Ben tests on `preview`. Fixes go on a new `build/…` branch and PR through the same gate. Don't start C until Ben says in the session that the version is ready.

## C. Release PR

On Ben's confirmation, branch `release/<x.y.z>` from the newest `main`. The 1.0.0 release PR (`f5a21a98`) is the worked example: `git show --stat f5a21a98`.

1. **Changelog date:** the entry's `date: '<YYYY-MM-DD>'`, the expected release day. Update its highlights for anything added since the start. Update any test that pins the entry (1.0.0: `content-truthfulness.test.ts`, `changelog-security-page.test.tsx`).
2. **Move the spec and log:** `git mv SPEC.md docs/<x.y.z>/SPEC.md` and `git mv PROGRESS.md docs/<x.y.z>/PROGRESS.md`. Then fix relative links in both (they now sit two levels down), mark open phases and the release milestone done, and sync any decisions still only in PROGRESS into SPEC §10 (`spec-amend`). Leave them without front matter.
3. **Freeze the folder:**
   - `docs/_config.yml`: add a `defaults` scope for `path: "<x.y.z>"` like the other frozen folders (`nav_exclude: true`, `search_exclude: true`, `render_with_liquid: false`), and update the "Frozen version docs" comment's range.
   - `scripts/ci/check-docs-links.rb`: widen the `FROZEN` regex so the new folder isn't scanned as a link source.
   - `scripts/ci/check-docs-terms.mjs`: widen its frozen-folder skip and the comment.
   - `.claude/settings.json`: add `"Edit(**/docs/<x.y.z>/**)"` to `permissions.ask`, next to the other frozen folders.
4. **History page:** `docs/history/<x.y.z>.md` with front matter (`title: <x.y.z>`, `parent: History`, `nav_order:` one more than the last), shaped like `docs/history/1.0.0.md`: `# <x.y.z>: <title>`, the Spec and PROGRESS links and the release date, a summary, `## What changed` with one bullet per build PR (PR number and milestones), then breaking changes and upgrade notes. Add a row to `docs/history/index.md`.
5. **Docs site:** `docs/index.md` (the "latest spec" line), the reference pages the version changed (error codes, repo layout, configuration), the guides, and the upgrading page.
6. **Repo docs:** a row in CLAUDE.md's Versions table (`Built and merged (PR #…); released as tag <x.y.z>. <summary>. Frozen; never edit except to fix links`), the "SPEC.md is the source of truth" paragraph back to "No version is being built", the Layout block's frozen range (`0.1.0 … <x.y.z>/`), STACK.md's version section as shipped, and the README if it names the version.
7. Commit as `release: <x.y.z> (FR-<release requirement>)`, push, run the `ci-gate-loop` (the code changes in step 1 and 3 give it a CI run), then open the PR to `main`. **Ben merges it.**

## D. Tag and release

**Precondition (once):** the `production` GitHub environment exists with Ben as required reviewer, the secrets and variables in `docs/operations/releases.md`, and deployment branches and tags `main` + `*.*.*`. Check with `gh api repos/{owner}/{repo}/environments/production --jq '{reviewers: .protection_rules, policy: .deployment_branch_policy}'`. If it's missing or has no reviewer, **stop and tell Ben. Don't publish.**

1. **Ready:** the release PR is merged; `docs/<x.y.z>/SPEC.md` exists; CLAUDE.md has the row; the changelog entry has its date.
2. **Find the commit:** `git fetch origin && gh run list --workflow ci.yml --branch main --status success --limit 1 --json headSha,url`. CI skips docs-only commits, so this may not be `origin/main`'s head.
3. **Hard stop: confirm with Ben** in the session, naming both: the version `x.y.z` and the full SHA, with its subject line. Wait for an explicit yes. Approval of an earlier stage doesn't count.
4. **Check:** `git checkout --detach <sha> && bash scripts/ci/check-version.sh <x.y.z>`. It must pass (it also requires the changelog date). Return to your branch afterwards.
5. **Tag:** `git tag -a <x.y.z> <sha> -m "Tevrin <x.y.z>"` then `git push origin <x.y.z>`.
6. **Notes:** write them to a scratch file from `docs/history/<x.y.z>.md` (the summary and What changed) and the changelog highlights, with links to the docs site's history page.
7. **Release:** `gh release create <x.y.z> --verify-tag --latest --title "Tevrin <x.y.z>" --notes-file <notes>` (add `--generate-notes` for the PR list if Ben wants it). This publishes and starts the production deploy.
8. **Watch:** `gh run list --workflow deploy.yml --event release --limit 1 --json databaseId,url`, then `gh run watch <id> --exit-status` in the background. Tell Ben the run is waiting for his approval of the `production` environment. Report the result and the smoke test from the job summary.
9. If the deploy fails, follow the job summary's rollback steps and tell Ben. **Don't re-tag.**

## Never

- move, delete or re-push a tag a release uses: ship a fix as the next patch version
- push to `main`, merge a PR, force-push, or amend a pushed commit
- tag or publish without Ben's confirmation of the version **and** the commit in this session
- create a pre-release and promote it later (promotion sends `released`, not `published`, so nothing deploys): publish a new patch version
- backfill an old version's release without `--latest=false` (it must never become the latest)
- touch production any other way (Railway CLI or MCP) unless Ben asks explicitly in the session
