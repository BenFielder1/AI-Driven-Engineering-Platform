-- Tevrin 1.1.0, PR 4 (SPEC FR-615): roll a Build project's lifecycle state back onto the retired `projects` columns.
--
-- From PR 4 a Build project's phase, status, checkpoint, approval mode and review counts live only on its current SDLC
-- pipeline run (`pipeline_runs`, the run whose subject is the project's current release version). The `projects`
-- columns of the same names are kept, nullable and no longer written, so the previous release can run again: that
-- release reads them. This script copies every Build project's state from its current run back onto them, so the moves
-- made since PR 4 are not lost, then fills any value still missing (a project with no run) with the old defaults.
--
-- It is idempotent and changes nothing else. Run it with psql against the environment's database:
--   1. before deploying the previous image (so it starts on current values), and
--   2. again once the previous image is live, if any move happened in between.
-- See docs/operations/upgrading-to-1.1.0.md, "Rolling back PR 4".

BEGIN;

UPDATE projects AS p
SET current_phase       = r.current_stage,
    status              = r.pack_status,
    checkpoint          = r.checkpoint,
    approval_mode       = r.approval_mode,
    review_cycle        = COALESCE((r.iterations ->> 'review')::int, 0),
    extra_review_cycles = r.extra_review_cycles
FROM pipeline_runs AS r
WHERE p.kind = 'sdlc'
  AND r.project_id = p.id
  AND r.pipeline_id = 'sdlc'
  AND r.subject_id = COALESCE(p.current_release_version_id, (SELECT v.id FROM release_versions AS v WHERE v.project_id = p.id ORDER BY v.created_at DESC, v.id DESC LIMIT 1));

-- A project without a run (none is expected; the start-up check reports any) and engine or app projects get the values
-- the previous release created projects with.
UPDATE projects
SET current_phase       = COALESCE(current_phase, 'refinement'),
    status              = COALESCE(status, 'active'),
    checkpoint          = COALESCE(checkpoint, 1),
    approval_mode       = COALESCE(approval_mode, 'advisory'),
    review_cycle        = COALESCE(review_cycle, 0),
    extra_review_cycles = COALESCE(extra_review_cycles, 0)
WHERE current_phase IS NULL
   OR status IS NULL
   OR checkpoint IS NULL
   OR approval_mode IS NULL
   OR review_cycle IS NULL
   OR extra_review_cycles IS NULL;

COMMIT;
