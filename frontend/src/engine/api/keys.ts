/**
 * Query keys of the engine UI, all under `['engine']` so a host can refresh every engine view at once (after a live
 * reconnect, `invalidateEngineQueries`). Run-scoped keys sit under `run(runId)`, so a live message for a run refreshes
 * its timeline, artifacts and gates together.
 */
export const engineKeys = {
  all: ['engine'] as const,
  pipelines: () => [...engineKeys.all, 'pipelines'] as const,
  /** FR-466: the pipelines read through one project (a user pack's drafts); under `pipelines()`, so both refresh together. */
  projectPipelines: (projectId: string) => [...engineKeys.pipelines(), 'project', projectId] as const,
  /** FR-466: `projectId` when read through a project (a user pack's draft); the content is the same for a hash. */
  definition: (pipelineId: string, hash: string, projectId: string | null = null) =>
    [...engineKeys.all, 'definition', pipelineId, hash, projectId ?? 'registry'] as const,
  /** FR-449: a definition's graph; immutable per hash, like the definition. */
  definitionGraph: (pipelineId: string, hash: string, projectId: string | null = null) =>
    [...engineKeys.all, 'definition-graph', pipelineId, hash, projectId ?? 'registry'] as const,
  promptStats: (pipelineId: string, projectId: string | null) =>
    [...engineKeys.all, 'prompt-stats', pipelineId, projectId ?? 'all'] as const,
  projectRuns: (projectId: string) => [...engineKeys.all, 'project', projectId, 'runs'] as const,
  run: (runId: string) => [...engineKeys.all, 'run', runId] as const,
  runDetail: (runId: string) => [...engineKeys.run(runId), 'detail'] as const,
  stages: (runId: string) => [...engineKeys.run(runId), 'stages'] as const,
  timeline: (runId: string) => [...engineKeys.run(runId), 'timeline'] as const,
  /** FR-568, FR-571: the whole timeline in one query (the Why panel, a failed run), apart from the paged list's. */
  timelineAll: (runId: string) => [...engineKeys.run(runId), 'timeline-all'] as const,
  replay: (runId: string) => [...engineKeys.run(runId), 'replay'] as const,
  artifacts: (runId: string) => [...engineKeys.run(runId), 'artifacts'] as const,
  artifactVersion: (runId: string, key: string, version: number) =>
    [...engineKeys.artifacts(runId), 'version', key, version] as const,
  artifactDiff: (runId: string, key: string, from: number, to: number) =>
    [...engineKeys.artifacts(runId), 'diff', key, from, to] as const,
  gates: (runId: string) => [...engineKeys.run(runId), 'gates'] as const,
  /** FR-375: the run's outcome scores (declared and free-form, with superseded ones). */
  outcomes: (runId: string) => [...engineKeys.run(runId), 'outcomes'] as const,
  /** FR-372: a project's source-of-truth (`scope: project`) artifacts; one history per key, shared by its pipelines. */
  projectArtifacts: (projectId: string) => [...engineKeys.all, 'project', projectId, 'project-artifacts'] as const,
  projectArtifact: (projectId: string, key: string) => [...engineKeys.projectArtifacts(projectId), key] as const,
  /** The versions as read through one declaring pipeline (the section reads each key through one pipeline). */
  projectArtifactVersions: (projectId: string, key: string, pipelineId: string) =>
    [...engineKeys.projectArtifact(projectId, key), pipelineId] as const,
  /** FR-363: a map execution's item lists (every status filter), refreshed together by a live `mapProgress`. */
  mapItemsAll: (runId: string, executionId: string) => [...engineKeys.run(runId), 'map-items', executionId] as const,
  /** FR-363: a map execution's items, per status filter. */
  mapItems: (runId: string, executionId: string, status: string | null) =>
    [...engineKeys.mapItemsAll(runId, executionId), status ?? 'all'] as const,
  /** FR-307: the gate inbox, per filter (all filters sit under `gateInboxAll`, so a decision refreshes every one). */
  gateInboxAll: () => [...engineKeys.all, 'gate-inbox'] as const,
  gateInbox: (pipelineId: string | null) => [...engineKeys.gateInboxAll(), pipelineId ?? 'all'] as const,
}
