-- Tevrin 1.1.0, PR 4 (SPEC FR-614, FR-615): roll forward again after a rollback to the previous release.
--
-- While the previous release ran, it wrote each Build project's lifecycle state to the `projects` columns (and copied it
-- onto the project's run, without `extra_review_cycles`, which it doesn't know). PR 4 reads the state only from the run, and
-- its migration (M128ProjectStateNullable) has already been applied, so it won't copy again. This script does that copy: the
-- `projects` values win wherever the current SDLC run differs, as in M128's own copy (CopyStateToRunsSql). It is idempotent
-- and changes only pipeline_runs. Run it with psql after the PR 4 image is live again, and again if an old replica saved a
-- move in between (see docs/operations/upgrading-to-1.1.0.md, "Rolling back PR 4").
--
-- The current run is the run of the project's current release version: current_release_version_id, or the project's newest
-- version when it is null (the rule the application uses).

BEGIN;

UPDATE pipeline_runs AS r
SET current_stage       = p.current_phase,
    pack_status         = p.status,
    status              = CASE WHEN p.status = 'released' THEN 'completed' ELSE 'active' END,
    completed_at        = CASE WHEN p.status = 'released' THEN COALESCE(r.completed_at, p.updated_at) ELSE NULL END,
    checkpoint          = p.checkpoint,
    approval_mode       = p.approval_mode,
    iterations          = jsonb_set(r.iterations, ARRAY['review'], to_jsonb(p.review_cycle)),
    extra_review_cycles = p.extra_review_cycles
FROM projects AS p
WHERE p.kind = 'sdlc'
  AND r.project_id = p.id
  AND r.pipeline_id = 'sdlc'
  AND r.subject_id = COALESCE(p.current_release_version_id, (SELECT v.id FROM release_versions AS v WHERE v.project_id = p.id ORDER BY v.created_at DESC, v.id DESC LIMIT 1))
  AND p.current_phase IS NOT NULL
  AND p.status IS NOT NULL
  AND p.checkpoint IS NOT NULL
  AND p.approval_mode IS NOT NULL
  AND (r.current_stage, r.pack_status, r.checkpoint, r.approval_mode, COALESCE((r.iterations ->> 'review')::int, 0), r.extra_review_cycles)
      IS DISTINCT FROM (p.current_phase, p.status, p.checkpoint, p.approval_mode, p.review_cycle, p.extra_review_cycles);

COMMIT;
