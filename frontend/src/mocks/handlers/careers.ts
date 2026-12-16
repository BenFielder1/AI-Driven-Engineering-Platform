import type { Schemas } from '../../api/client'
import applicationRecordSchema from './careers-schemas/application_record.schema.json'
import candidateContactSchema from './careers-schemas/candidate_contact.schema.json'
import coverLetterSchema from './careers-schemas/cover_letter.schema.json'
import digestStatsSchema from './careers-schemas/digest_stats.schema.json'
import fitSchema from './careers-schemas/fit.schema.json'
import fitAssessmentSchema from './careers-schemas/fit_assessment.schema.json'
import jobSchema from './careers-schemas/job.schema.json'
import jobPostingSchema from './careers-schemas/job_posting.schema.json'
import masterCvSchema from './careers-schemas/master_cv.schema.json'
import searchProfileSchema from './careers-schemas/search_profile.schema.json'
import submissionSchema from './careers-schemas/submission.schema.json'
import tailoredCvSchema from './careers-schemas/tailored_cv.schema.json'
import { seedPipelineRun, type StoredPipelineRun } from './pipeline-store'
import type { StoredProject } from './projects'

type Definition = Schemas['PipelineDefinitionDto']
type Stage = Schemas['PipelineStageDefinitionDto']
type Item = Omit<Schemas['PipelineTimelineItemDto'], 'id' | 'at'>

/**
 * The careers pack (backend src/Tevrin.Packs/Packs/careers) as GET /definitions/{hash} returns it: the DTO
 * `PipelineDtoMapper.ToDefinitionDto` builds from Definitions/*.pipeline.yaml, with each artifact's schema from Schemas/
 * (copied verbatim into careers-schemas/; fr380-careers-pipeline.test.tsx checks the copies and the stage order against
 * the backend files). Hashes are stand-ins.
 */
const next = (to: string): Stage['transitions'][number] => ({ kind: 'next', to, on: null, title: null, maxIterations: null, maxIterationsSetting: null })

const stage = (s: Partial<Stage> & Pick<Stage, 'id' | 'title' | 'status' | 'kind'>): Stage => ({
  agentKey: null,
  inputs: [],
  output: null,
  gate: null,
  transitions: [],
  branches: null,
  fanOut: null,
  variants: null,
  map: null,
  conversation: null,
  routes: [],
  veto: false,
  onVetoTo: null,
  ...s,
})

type ArtifactDef = Schemas['PipelineArtifactDefinitionDto']
const artifact = (key: string, title: string, format: ArtifactDef['format'], schema: unknown, extra: Partial<ArtifactDef> = {}): ArtifactDef => ({
  key,
  title,
  format,
  scope: 'run',
  input: false,
  schema: schema ?? null,
  ...extra,
})

export const jobApplicationDefinition: Definition = {
  pipelineId: 'job-application',
  title: 'Job application',
  version: 1,
  hash: '7a0b1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b',
  packId: 'careers',
  start: ['scout'],
  stages: [
    stage({ id: 'scout', title: 'Scout the posting', kind: 'agent', status: 'scouting', agentKey: 'job-scout', inputs: ['job_posting', 'search_profile'], output: 'job', transitions: [next('assess')], veto: true }),
    stage({ id: 'assess', title: 'Assess the fit', kind: 'agent', status: 'assessing', agentKey: 'fit-scorer', inputs: ['job', 'master_cv', 'search_profile'], output: 'fit_assessment', transitions: [next('score')] }),
    stage({ id: 'score', title: 'Score the fit', kind: 'code', status: 'scoring', inputs: ['job', 'fit_assessment', 'search_profile'], output: 'fit', transitions: [next('tailor')], veto: true }),
    stage({ id: 'tailor', title: 'Tailor the CV', kind: 'agent', status: 'tailoring', agentKey: 'cv-tailor', inputs: ['master_cv', 'job', 'fit', 'search_profile'], output: 'tailored_cv', transitions: [next('letter')] }),
    stage({
      id: 'letter',
      title: 'Write the cover letter',
      kind: 'agent',
      status: 'writing',
      agentKey: 'cover-letter-writer',
      inputs: ['master_cv', 'job', 'fit', 'tailored_cv', 'search_profile'],
      output: 'cover_letter',
      transitions: [next('render')],
    }),
    stage({ id: 'render', title: 'Render the application', kind: 'code', status: 'rendering', inputs: ['tailored_cv', 'cover_letter', 'candidate_contact', 'job', 'fit'], output: 'application_pack', transitions: [next('review')] }),
    stage({
      id: 'review',
      title: 'Review and send it yourself',
      kind: 'manual',
      status: 'reviewing',
      gate: { type: 'application_approval', modes: ['strict', 'advisory'], approves: 'application_pack' },
      transitions: [next('track'), { kind: 'on_reject', to: 'tailor', on: null, title: null, maxIterations: 3, maxIterationsSetting: null }],
    }),
    stage({ id: 'track', title: 'Track the application', kind: 'code', status: 'tracking', inputs: ['job', 'fit', 'job_posting', 'submission'], output: 'application_record' }),
  ],
  artifacts: [
    artifact('master_cv', 'Master CV', 'json', masterCvSchema, { scope: 'project' }),
    artifact('candidate_contact', 'Contact details', 'json', candidateContactSchema, { scope: 'project' }),
    artifact('search_profile', 'Search profile', 'json', searchProfileSchema, { scope: 'project' }),
    artifact('job_posting', 'Job posting', 'json', jobPostingSchema, { input: true }),
    artifact('submission', 'Mark sent', 'json', submissionSchema, { input: true }),
    artifact('job', 'Job', 'json', jobSchema),
    artifact('fit_assessment', 'Fit assessment', 'json', fitAssessmentSchema),
    artifact('fit', 'Fit', 'json', fitSchema),
    artifact('tailored_cv', 'Tailored CV', 'json', tailoredCvSchema),
    artifact('cover_letter', 'Cover letter', 'json', coverLetterSchema),
    artifact('application_pack', 'Application pack', 'markdown', null),
    artifact('application_record', 'Application record', 'json', applicationRecordSchema),
  ],
  statuses: [
    { name: 'scouting', generic: 'active' },
    { name: 'assessing', generic: 'active' },
    { name: 'scoring', generic: 'active' },
    { name: 'tailoring', generic: 'active' },
    { name: 'writing', generic: 'active' },
    { name: 'rendering', generic: 'active' },
    { name: 'reviewing', generic: 'active' },
    { name: 'tracking', generic: 'active' },
    { name: 'tracked', generic: 'completed' },
  ],
  runControl: 'engine',
  approvalModes: ['strict', 'advisory'],
  defaultApprovalMode: 'advisory',
  triggers: [
    { kind: 'manual', input: null },
    { kind: 'webhook', input: 'job_posting' },
  ],
  followUps: [],
  outcomes: [
    { metric: 'interview', title: 'Got an interview', kind: 'probability_brier', target: { stage: 'assess' }, prediction: { artifact: 'fit_assessment', path: 'interviewProbability' } },
    { metric: 'offer', title: 'Got an offer', kind: 'probability_brier', target: { stage: 'assess' }, prediction: { artifact: 'fit_assessment', path: 'offerProbability' } },
  ],
}

export const jobDigestDefinition: Definition = {
  pipelineId: 'job-digest',
  title: 'Job applications digest',
  version: 1,
  hash: '8b1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c',
  packId: 'careers',
  start: ['stats'],
  stages: [
    // `from_runs` inputs aren't plain keys, so `inputs` is empty (the DTO carries `StageDefinition.Inputs`).
    stage({ id: 'stats', title: 'Collect the stats', kind: 'code', status: 'collecting', output: 'digest_stats', transitions: [next('write')] }),
    stage({ id: 'write', title: 'Write the digest', kind: 'agent', status: 'writing', agentKey: 'digest-writer', inputs: ['digest_stats'], output: 'digest' }),
  ],
  artifacts: [artifact('digest_stats', 'Digest stats', 'json', digestStatsSchema), artifact('digest', 'Digest', 'markdown', null)],
  statuses: [
    { name: 'collecting', generic: 'active' },
    { name: 'writing', generic: 'active' },
    { name: 'digested', generic: 'completed' },
  ],
  runControl: 'engine',
  approvalModes: ['strict', 'advisory'],
  defaultApprovalMode: 'advisory',
  triggers: [
    { kind: 'manual', input: null },
    { kind: 'schedule', input: null },
  ],
  followUps: [],
  outcomes: [],
}

export const careersDefinitions = [jobApplicationDefinition, jobDigestDefinition]

const entered = (stageId: string, exitedAt: string | null = null): Item => ({ kind: 'stage_entered', stageId, iteration: 1, checkpoint: 1, exitedAt, outcome: null, error: null })
const agentRun = (stageId: string, agentKey: string, output: string): Item => ({
  kind: 'agent_run',
  stageId,
  agentKey,
  agentRunStatus: 'succeeded',
  model: 'claude-opus-5-5',
  promptVersion: '1',
  inputTokens: 1_000,
  outputTokens: 500,
  cost: 0.03,
  durationMs: 9_000,
  latencyMs: 800,
  error: null,
  input: `[system]\nYou are the ${agentKey}.\n\n[user]\nDo the ${stageId} work.`,
  inputTruncated: false,
  output,
  outputTruncated: false,
  // FR-393: the feedback the attempt was given (null: none).
  feedback: null,
})
const version = (artifactKey: string, artifactStatus: Schemas['ArtifactStatus']): Item => ({
  kind: 'artifact_version',
  artifactKey,
  artifactVersion: 1,
  artifactStatus,
  contentHash: `${artifactKey}-1`.padEnd(64, '0'),
})

const fitAssessment = '{"interviewProbability":0.7,"offerProbability":0.3,"requirements":[]}'

/** A job-application run past its approval, waiting on `submission` (Mark sent) at `track`. */
export function seedJobApplicationRun(project: StoredProject): StoredPipelineRun {
  return seedPipelineRun(project, {
    definition: jobApplicationDefinition,
    current: 'track',
    packStatus: 'tracking',
    status: 'waiting_on_input',
    checkpoint: 8,
    completedStages: ['scout', 'assess', 'score', 'tailor', 'letter', 'render', 'review'],
    timeline: [
      version('job_posting', 'locked'),
      entered('scout', '2026-11-20T10:02:00.000Z'),
      agentRun('scout', 'job-scout', '{"company":"Example Ltd","role":"Platform engineer"}'),
      version('job', 'locked'),
      entered('assess', '2026-11-20T10:04:00.000Z'),
      agentRun('assess', 'fit-scorer', fitAssessment),
      version('fit_assessment', 'locked'),
      { kind: 'gate_created', gateType: 'application_approval', gateStatus: 'pending' },
      { kind: 'gate_decided', gateType: 'application_approval', gateStatus: 'approved' },
      entered('track'),
    ],
    artifacts: [
      { key: 'job_posting', versions: [{ status: 'locked', content: '{"url":"https://jobs.example.com/1","text":"Platform engineer"}' }] },
      { key: 'job', versions: [{ status: 'locked', content: '{"company":"Example Ltd","role":"Platform engineer"}' }] },
      { key: 'fit_assessment', versions: [{ status: 'locked', content: fitAssessment }] },
      { key: 'application_pack', versions: [{ status: 'locked', content: '# Application\n\nPlatform engineer at Example Ltd.' }] },
    ],
    gates: [{ type: 'application_approval', status: 'approved', artifactKey: 'application_pack', artifactVersion: 1 }],
  })
}

/** A job-digest run at `write`. */
export function seedJobDigestRun(project: StoredProject): StoredPipelineRun {
  return seedPipelineRun(project, {
    definition: jobDigestDefinition,
    current: 'write',
    packStatus: 'writing',
    status: 'running',
    completedStages: ['stats'],
    timeline: [entered('stats', '2026-11-20T08:01:00.000Z'), version('digest_stats', 'locked'), entered('write')],
    artifacts: [{ key: 'digest_stats', versions: [{ status: 'locked', content: '{"windowDays":30,"sent":0}' }] }],
  })
}
