---
title: Upgrading to 1.1.0
parent: Operations
nav_order: 14
---

# Upgrading to 1.1.0

1.1.0 ships in several pull requests. This page covers what each changes for a running instance and how to roll it back. It grows as the pull requests land (SPEC FR-689).

## Rolling back PR 4 (one state store for Build projects)

From PR 4, a Build project's phase, status, checkpoint, approval mode and review counts are kept only on its current pipeline run (SPEC FR-614). The matching `projects` columns stay in the database, nullable and no longer written, so the previous release can still run (FR-615). PR 7 drops them.

The previous release reads those columns. Moves made since PR 4 exist only on the runs, so copy them back before you roll back. While both releases could be running, an old replica's save can undo a PR 4 move (it copies its own, older project values onto the run). So keep the switch short and single-writer:

1. **Freeze writes.** Scale the API to one replica and ask people to stop moving projects for the few minutes the switch takes. Background jobs may keep running; their moves are copied back in step 4.
2. **Copy the state back.** Run the copy-back script against the environment's database. It is idempotent, changes only the retired columns, and fills any value still missing (a project created by PR 4 has none) with the previous release's defaults:

   ```bash
   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f deploy/scripts/rollback-1.1.0-state.sql
   ```

3. **Deploy the previous image.** Leave the schema as it is. The PR 4 migration (`M128ProjectStateNullable`) only made the columns nullable and added `pipeline_runs.extra_review_cycles`, which the previous release ignores.
4. **Run the copy-back script again** once the previous image is the only one running. This covers moves and projects that PR 4 replicas wrote between steps 2 and 3. A project created in that window has a run but empty columns until this step, so run it straight after the deploy.
5. Lift the freeze.

### Rolling forward again

PR 4's migration has already run, so deploying PR 4 again doesn't copy the previous release's moves (or the extra review cycles it granted) onto the runs. Copy them with the roll-forward script. It is idempotent and changes only `pipeline_runs`:

1. Freeze writes as above, then deploy the PR 4 image.
2. Once only PR 4 replicas run, copy the state forward:

   ```bash
   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f deploy/scripts/rollforward-1.1.0-state.sql
   ```

3. Lift the freeze. Run the script again if an old replica saved a move after step 2.

Both scripts find a project's current run the same way the application does: the run of `current_release_version_id`, or of the project's newest release version when that is empty.

### The start-up check

At start-up, the API logs a warning that lists the ids of any Build project with no pipeline run for its current version. The readiness health check (`/health/ready`) then reports `build-runs` as degraded with only the count, because the endpoint is public. It still answers 200, so the deploy carries on. No such project is expected. If one appears, restore its run from a backup before PR 7 drops the old columns.
