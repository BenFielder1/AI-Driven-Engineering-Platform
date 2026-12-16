---
name: characterisation-snapshot
description: "Use when a Tevrin SDLC characterisation snapshot (backend/tests/Tevrin.IntegrationTests/Characterisation/Snapshots) or a golden prompt file (backend/tests/Tevrin.UnitTests/Agents/Golden) differs on CI, when check-snapshots-frozen.sh or check-snapshots-rebaseline.sh fails, or before any change that would alter SDLC behaviour or an SDLC agent prompt on purpose. Default: fix the code, not the snapshot. A deliberate change needs Ben's decision and a re-baseline of both freeze checks."
---

# SDLC characterisation snapshots and golden prompts

The snapshots record, end to end, what each SDLC scenario leaves in the database (§4.58, FR-260). They are the behaviour contract the engine refactors were checked against. They were frozen in 0.7.0 (M54, FR-261) and re-baselined **once**, for the rename to Tevrin (FR-328, commit `4865d264`). The SDLC golden prompt files are frozen the same way. Read `backend/tests/Tevrin.IntegrationTests/Characterisation/README.md` for what a snapshot holds and how it's normalised.

## What's frozen, and what isn't

| Files | Frozen? | Checked by |
| --- | --- | --- |
| `backend/tests/Tevrin.IntegrationTests/Characterisation/Snapshots/*.json` | **yes**, byte for byte since `4865d264` | `scripts/ci/check-snapshots-frozen.sh` (Backend job), the `characterisation` integration shard |
| `backend/tests/Tevrin.UnitTests/Agents/Golden/*.txt` (SDLC agent prompts) | **yes**, same commit | `check-snapshots-frozen.sh`, `GoldenPromptTests` |
| both of the above, compared with their pre-rename copies with `tevrin`→`aide` and hashes dropped | **yes** | `scripts/ci/check-snapshots-rebaseline.sh` (bases: M54 for snapshots, M59 for prompts) |
| `backend/tests/Tevrin.Pack.Careers.Tests/Golden/`, `Tevrin.Pack.Studio.Tests/Golden/` (pack renders) | no: ordinary golden files | their own tests; rewrite with the test's env var (e.g. `CAREERS_WRITE_GOLDEN=<dir>`) when the pack's render changes on purpose, and say why in the commit |

Snapshots are generated. **Never edit one by hand**, never reformat one, never delete one to make a test pass (a missing snapshot fails anyway).

## A snapshot or golden prompt differs on CI

The default answer is **the code changed SDLC behaviour: fix the code.**

1. Find what differs. The failing test prints a unified-style diff of the first differing lines. For the whole file:
   ```bash
   gh run download <run id> -n backend-integration-characterisation -D <scratch dir>
   ```
   The actual snapshot is under `characterisation/<scenario>.json`. Diff it against the committed file.
2. Read the diff as behaviour: an extra or missing transition, gate, artifact version, job, agent run or event; a changed status, checkpoint, actor or prompt version. Trace it to the change in this branch (`git diff <base>..HEAD` over `Tevrin.Domain`, `Tevrin.Api/Agents`, `Tevrin.Pack.Sdlc`, `sdlc.pipeline.yaml`, `Tevrin.Engine.*`, `Agents/Prompts/*.md`).
3. Decide:
   - **Unintended** (the usual case: a refactor, a shared engine change, a reordering): send it to the owning agent to restore the old behaviour, with the diff. Go round the `ci-gate-loop` until the `characterisation` shard is green with the committed files unchanged.
   - **Only ordering or normalisation** (ids numbered differently, an unsorted set): the normaliser may be missing a rule. That's still a change to a frozen check. Treat it as deliberate (below), because the fix changes `SnapshotNormaliser.cs` and possibly the files.
   - **Intended** (the version's spec asks for different SDLC behaviour or a different SDLC prompt): go to the next section.

A failing `GoldenPromptTests` means an SDLC prompt template (`Tevrin.Infrastructure/Agents/Prompts/*.md`) or its rendering changed. Same rule: restore it unless a spec decision changes the prompt.

## A deliberate change

The freeze has no switch. Changing a snapshot or golden prompt means **retiring or moving both freeze checks**, so it needs a recorded decision from Ben before any file changes.

1. **Stop and ask Ben** in the session. Say which scenarios or prompts change, what behaviour changes and which requirement asks for it, and propose a decision. Don't proceed on an `assumed` decision.
2. **Record it** with the `spec-amend` skill: a `D-<x.y.z>-n` decision (By: `Ben`, `agreed`) that names the requirement, the scenarios and prompts that change, and how the freeze continues (below). Add the requirement if there isn't one.
3. **Produce the new files on CI**, not by hand. Commit the behaviour change first. The differing scenarios fail and write their actual output to `backend/TestResults/characterisation/`, which CI uploads: `gh run download <id> -n backend-integration-characterisation`. For golden prompts, the unit test results artifact (`backend-test-results`) or a local `UPDATE_GOLDEN_PROMPTS=1` run of only `GoldenPromptTests` (unit tests, no Docker) writes them. Review every changed file against the intended behaviour. Each difference must be explained by the decision.
4. **Move the freeze** in the same commit as the new files (with `stack-ci-engineer`):
   - `check-snapshots-frozen.sh`: the files are now compared with the new commit. Use the pattern from FR-328: set `rebaseline` empty in the re-baseline commit (it can't name its own SHA), then set it to that commit's SHA in the next commit. Update the header comment with the decision ID.
   - `check-snapshots-rebaseline.sh`: it requires the files to equal the pre-rename copies after name mapping, so any behaviour change fails it. Either retire it (remove the CI steps that run it and its `.test.sh`, D-<x.y.z>-n) or limit it to files the decision doesn't change. Ben chooses in step 1.
   - The Characterisation `README.md`: the freeze rule section names the new baseline and decision.
5. Commit as `phase M<n>: … re-baseline the characterisation snapshots (FR-…, D-<x.y.z>-n)`, run the `ci-gate-loop`, then the follow-up commit that sets the SHA. Note both commits in PROGRESS.md.

Adding a **new** scenario follows steps 2–5 too: its first snapshot is new content in a frozen folder.

## Never

- edit, reformat or delete a file under `Snapshots/` or `Agents/Golden/` by hand
- run the characterisation tests locally (they need PostgreSQL in Docker): CI produces the files
- change a freeze script's base or skip list to make a red run green without the recorded decision
