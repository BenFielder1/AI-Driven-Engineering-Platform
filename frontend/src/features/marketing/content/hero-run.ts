/**
 * FR-559, FR-561, D-1.0.0-97: the job-application pipeline as the hero run and the sample run draw it. Stage ids and
 * titles are the careers pack's (backend/src/Tevrin.Packs/Packs/careers/Definitions/job-application.pipeline.yaml, version 2);
 * `by` names who does the work, agents as roles (the stage's agent, or the rule or step that runs it). Kept apart from
 * demo-run.ts so `/` doesn't load the sample run's fixture data.
 */
export type JobStageKind = 'agent' | 'rule' | 'step' | 'gate'

export interface JobStage {
  /** The stage id in the definition. */
  id: 'scout' | 'assess' | 'score' | 'tailor' | 'letter' | 'render' | 'review' | 'track'
  title: string
  by: string
  kind: JobStageKind
}

export const jobApplicationStages: readonly JobStage[] = [
  { id: 'scout', title: 'Scout the posting', by: 'Job scout', kind: 'agent' },
  { id: 'assess', title: 'Assess the fit', by: 'Fit scorer', kind: 'agent' },
  { id: 'score', title: 'Score the fit', by: 'Fit score rule', kind: 'rule' },
  { id: 'tailor', title: 'Tailor the CV', by: 'CV tailor and fact checker', kind: 'agent' },
  { id: 'letter', title: 'Write the cover letter', by: 'Cover letter writer and fact checker', kind: 'agent' },
  { id: 'render', title: 'Render the application', by: 'Render step', kind: 'step' },
  { id: 'review', title: 'Review and send it yourself', by: 'You', kind: 'gate' },
  { id: 'track', title: 'Track the application', by: 'Tracking rule', kind: 'rule' },
]

/** The position of the gate in the list (1-based, as the hero's step counter counts). */
export const GATE_STEP = jobApplicationStages.findIndex((s) => s.kind === 'gate') + 1

/** The hero run's words (§4.127's status words). */
export const heroRunCopy = {
  /** FR-559: the preview's accessible name. */
  label: 'A sample job-application run, waiting for your approval',
  pipeline: 'Job application',
  run: 'Sample run',
  states: { pending: 'Not started', running: 'Running', done: 'Done' },
  gate: { pending: 'Not started', waiting: 'Waiting for you', approved: 'Approved' },
  runWords: { running: 'Running', waiting: 'Waiting for you', done: 'Done' },
  approve: 'Approve',
  reject: 'Reject',
  artefact: 'Application pack v1',
} as const
