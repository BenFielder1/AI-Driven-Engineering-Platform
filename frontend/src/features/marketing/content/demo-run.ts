import type { RunWord } from '../../../components/brand/segment-states'
import { jobApplicationStages, type JobStage } from './hero-run'

/**
 * FR-561 (D-1.0.0-92, D-1.0.0-97): the sample run on `/demo`, a recorded-style replay of one job-application run with
 * example data. Everything here is made up (the candidate, the company, the posting) and labelled as a sample; nothing
 * is fetched. The stages are the careers pack's (hero-run.ts), and every JSON artefact validates against its schema in
 * backend/src/Tevrin.Packs/Packs/careers/artifacts/ (demo-run.test.ts). The fit is what the pack's fit-score rule computes from
 * the job and the fit assessment, and the record is what its track rule writes. The Markdown application pack follows
 * the render step's layout (Tevrin.Packs.Tests/Careers/Golden/application_pack.md).
 */

export const DEMO_RUN_ID = '0193f2a4-7c1e-7b3a-9f4e-2d6c8a1b5e90'

const POSTING_URL = 'https://jobs.example.com/fernhill-foods/data-analyst'
const SENT_AT = '2026-12-14T10:42:00Z'

/** The run's artefacts: JSON ones carry their schema's object, the application pack its Markdown. */
export type DemoArtefactKey =
  | 'job_posting'
  | 'job'
  | 'fit_assessment'
  | 'fit'
  | 'tailored_cv'
  | 'cover_letter'
  | 'application_pack'
  | 'submission'
  | 'application_record'

export type DemoArtefact =
  | { key: Exclude<DemoArtefactKey, 'application_pack'>; title: string; format: 'json'; by: string; content: Record<string, unknown> }
  | { key: 'application_pack'; title: string; format: 'markdown'; by: string; content: string }

const job = {
  company: 'Fernhill Foods',
  title: 'Data Analyst',
  location: 'Bristol, UK',
  workMode: 'hybrid',
  salary: { min: 38000, max: 45000, currency: 'GBP', period: 'year' },
  closingDate: '2027-01-15',
  requirements: [
    { id: 'r1', text: 'Strong SQL for reporting and data cleaning', kind: 'must' },
    { id: 'r2', text: 'Dashboards in Power BI or a similar tool', kind: 'must' },
    { id: 'r3', text: 'Explaining findings to colleagues who aren’t analysts', kind: 'must' },
    { id: 'r4', text: 'Python for analysis', kind: 'nice' },
    { id: 'r5', text: 'Experience in food or retail supply chains', kind: 'nice' },
  ],
  responsibilities: ['Own the weekly sales and waste reports', 'Build dashboards for the supply team', 'Answer ad hoc questions from buyers'],
  keywords: ['SQL', 'Power BI', 'forecasting', 'stakeholders'],
  applyUrl: POSTING_URL,
  summary: 'A hybrid data analyst role in Bristol, building reports and dashboards for a food supplier’s supply and buying teams.',
}

const fitAssessment = {
  matches: [
    { requirementId: 'r1', match: 'met', evidence: ['ach-sql-reporting', 'skill-sql'], note: 'Moved monthly reporting to SQL views.' },
    { requirementId: 'r2', match: 'met', evidence: ['ach-dashboards', 'skill-powerbi'], note: 'Builds the operations dashboards.' },
    { requirementId: 'r3', match: 'partial', evidence: ['ach-survey'], note: 'Presented survey results to a board once.' },
    { requirementId: 'r4', match: 'met', evidence: ['ach-forecast', 'skill-python'], note: 'Wrote a demand forecast in Python.' },
    { requirementId: 'r5', match: 'missing', evidence: [], note: 'Logistics, but not food or retail.' },
  ],
  strengths: ['Daily dashboards used by an operations team', 'SQL reporting at month end'],
  gaps: ['No food or retail experience', 'Only one example of presenting to people who aren’t analysts'],
  dealBreakersHit: [],
  interviewProbability: 0.35,
  offerProbability: 0.12,
  reason: 'Every must is met or partly met, with evidence from the master CV. The one gap is a nice to have.',
}

/**
 * The fit-score rule (rules/fit-score.rule.yaml) on the job and the assessment: musts weigh 3 and nice to haves 1; met
 * counts 1, partial 0.5 and missing 0. (3 + 3 + 1.5 + 1 + 0) / 11 = 77, strong. demo-run.test.ts recomputes it.
 */
const fit = {
  score: 77,
  band: 'strong',
  counts: { met: 3, partial: 1, missing: 1 },
  mustMissing: [],
  dealBreakersHit: [],
}

const tailoredCv = {
  headline: 'Data analyst: SQL, Power BI and forecasting for operations teams',
  summary: [{ text: 'Data analyst with three years of reporting and dashboards for an operations team.', sources: ['sum-analyst'] }],
  experience: [
    {
      roleId: 'role-brightline',
      employer: 'Brightline Logistics',
      title: 'Data Analyst',
      start: '2022-09',
      bullets: [
        { text: 'Built the Power BI dashboards the operations team uses every morning to plan deliveries', sources: ['ach-dashboards'] },
        { text: 'Moved monthly reporting from spreadsheets to SQL views, cutting the close from five days to two', sources: ['ach-sql-reporting'] },
        { text: 'Wrote a demand forecast in Python for depot staffing', sources: ['ach-forecast'] },
      ],
    },
    {
      roleId: 'role-harbourside',
      employer: 'Harbourside Housing Trust',
      title: 'Research Assistant',
      start: '2020-07',
      end: '2022-08',
      bullets: [{ text: 'Ran the tenant survey and presented the results to the board in plain language', sources: ['ach-survey'] }],
    },
  ],
  education: [{ institution: 'Kingsbridge University', qualification: 'BSc Mathematics', start: '2017-09', end: '2020-06', sources: ['edu-bsc'] }],
  skills: [
    { name: 'SQL', sources: ['skill-sql'] },
    { name: 'Power BI', sources: ['skill-powerbi'] },
    { name: 'Python', sources: ['skill-python'] },
  ],
}

const coverLetter = {
  greeting: 'Dear Fernhill Foods hiring team,',
  paragraphs: [
    { text: 'I’m applying for the Data Analyst role in Bristol. I build the reports and dashboards an operations team runs its day on.', sources: ['sum-analyst', 'job:r2'] },
    {
      text: 'At Brightline Logistics I moved monthly reporting from spreadsheets to SQL views, cutting the close from five days to two, and I built the Power BI dashboards the team plans deliveries with.',
      sources: ['ach-sql-reporting', 'ach-dashboards', 'job:r1', 'job:r2'],
    },
    { text: 'I also wrote a demand forecast in Python, and I enjoy turning numbers into a plain story, as I did for a housing trust’s board.', sources: ['ach-forecast', 'ach-survey', 'job:r3', 'job:r4'] },
  ],
  signOff: 'Kind regards,',
}

const applicationPack = `# Application: Data Analyst, Fernhill Foods

> Fit 77 (strong) · ${POSTING_URL} · Review before sending: Tevrin sends nothing.

---

# Sam Rivera
Data analyst: SQL, Power BI and forecasting for operations teams
sam.rivera@example.com · Bristol, UK

## Summary

Data analyst with three years of reporting and dashboards for an operations team.

## Experience

### Data Analyst, Brightline Logistics
Sep 2022 – present

- Built the Power BI dashboards the operations team uses every morning to plan deliveries
- Moved monthly reporting from spreadsheets to SQL views, cutting the close from five days to two
- Wrote a demand forecast in Python for depot staffing

### Research Assistant, Harbourside Housing Trust
Jul 2020 – Aug 2022

- Ran the tenant survey and presented the results to the board in plain language

## Education

- BSc Mathematics, Kingsbridge University (Sep 2017 – Jun 2020)

## Skills

SQL · Power BI · Python

---

# Cover letter

Dear Fernhill Foods hiring team,

${coverLetter.paragraphs.map((p) => p.text).join('\n\n')}

Kind regards,
Sam Rivera
`

const submission = { status: 'sent', sentAt: SENT_AT, channel: 'portal', notes: 'Sent through the Fernhill Foods careers site.' }

/** The track rule (rules/track.rule.yaml): applied when sent, with the posting URL, the fit and the run id. */
const applicationRecord = {
  status: 'applied',
  company: job.company,
  title: job.title,
  url: POSTING_URL,
  fitScore: fit.score,
  band: fit.band,
  sentAt: SENT_AT,
  channel: submission.channel,
  notes: submission.notes,
  runId: DEMO_RUN_ID,
}

export const demoArtefacts = {
  job_posting: {
    key: 'job_posting',
    title: 'Job posting',
    format: 'json',
    by: 'You (the run’s input)',
    content: {
      text: 'Fernhill Foods is hiring a Data Analyst in Bristol (hybrid). You will own our weekly sales and waste reports and build dashboards for the supply team. You have strong SQL, have built dashboards in Power BI or similar, and can explain findings to people who aren’t analysts. Python and food or retail experience are a plus. £38,000 to £45,000. Apply by 15 January 2027.',
      url: POSTING_URL,
      company: 'Fernhill Foods',
      title: 'Data Analyst',
      source: 'Company careers site',
    },
  },
  job: { key: 'job', title: 'Job', format: 'json', by: 'Job scout', content: job },
  fit_assessment: { key: 'fit_assessment', title: 'Fit assessment', format: 'json', by: 'Fit scorer', content: fitAssessment },
  fit: { key: 'fit', title: 'Fit', format: 'json', by: 'Fit score rule', content: fit },
  tailored_cv: { key: 'tailored_cv', title: 'Tailored CV', format: 'json', by: 'CV tailor, checked by the CV fact checker', content: tailoredCv },
  cover_letter: {
    key: 'cover_letter',
    title: 'Cover letter',
    format: 'json',
    by: 'Cover letter writer, checked by the letter fact checker',
    content: coverLetter,
  },
  application_pack: { key: 'application_pack', title: 'Application pack', format: 'markdown', by: 'Render step', content: applicationPack },
  submission: { key: 'submission', title: 'Mark sent', format: 'json', by: 'You (the input Track the application waits for)', content: submission },
  application_record: { key: 'application_record', title: 'Application record', format: 'json', by: 'Tracking rule', content: applicationRecord },
} satisfies Record<DemoArtefactKey, DemoArtefact>

// ── The replay ──────────────────────────────────────────────────────────────────────────────────────────────────────

export type TimelineKind = 'run' | 'stage' | 'agent' | 'check' | 'artefact' | 'gate' | 'input'

export interface DemoTimelineEntry {
  /** Time since the run started, as the recording shows it. */
  at: string
  kind: TimelineKind
  text: string
  artefact?: DemoArtefactKey
}

export interface DemoStep {
  /** Stages done or approved after this step (§4.126's c). */
  completed: number
  /** The stage running or waiting after this step; null once the run is done. */
  current: JobStage['id'] | null
  word: RunWord
  entries: readonly DemoTimelineEntry[]
  /** A short summary, announced politely when the step plays. */
  summary: string
}

export const demoSteps: readonly DemoStep[] = [
  {
    completed: 0,
    current: 'scout',
    word: 'Running',
    summary: 'The run started. The job scout is reading the posting.',
    entries: [
      { at: '0:00', kind: 'run', text: 'Run started, in advisory mode' },
      { at: '0:00', kind: 'input', text: 'Job posting v1 supplied', artefact: 'job_posting' },
      { at: '0:00', kind: 'stage', text: 'Scout the posting started' },
      { at: '0:01', kind: 'agent', text: 'Job scout started' },
    ],
  },
  {
    completed: 1,
    current: 'assess',
    word: 'Running',
    summary: 'The job scout wrote the job. The fit scorer is assessing the fit.',
    entries: [
      { at: '0:08', kind: 'artefact', text: 'Job v1 written by the job scout', artefact: 'job' },
      { at: '0:08', kind: 'stage', text: 'Assess the fit started' },
      { at: '0:09', kind: 'agent', text: 'Fit scorer started' },
    ],
  },
  {
    completed: 2,
    current: 'score',
    word: 'Running',
    summary: 'The fit assessment passed its evidence check. The fit is being scored.',
    entries: [
      { at: '0:19', kind: 'check', text: 'Fit evidence check passed: every match cites the master CV' },
      { at: '0:19', kind: 'artefact', text: 'Fit assessment v1 written by the fit scorer', artefact: 'fit_assessment' },
      { at: '0:19', kind: 'stage', text: 'Score the fit started' },
    ],
  },
  {
    completed: 3,
    current: 'tailor',
    word: 'Running',
    summary: 'The fit scored 77, strong. The CV tailor is tailoring the CV.',
    entries: [
      { at: '0:20', kind: 'artefact', text: 'Fit v1: 77, strong', artefact: 'fit' },
      { at: '0:20', kind: 'check', text: 'Fit threshold passed' },
      { at: '0:20', kind: 'stage', text: 'Tailor the CV started' },
      { at: '0:21', kind: 'agent', text: 'CV tailor started' },
    ],
  },
  {
    completed: 4,
    current: 'letter',
    word: 'Running',
    summary: 'The tailored CV passed its checks. The cover letter writer is writing.',
    entries: [
      { at: '0:39', kind: 'check', text: 'CV traceability passed: every line cites the master CV' },
      { at: '0:41', kind: 'check', text: 'CV fact checker passed' },
      { at: '0:41', kind: 'artefact', text: 'Tailored CV v1 written by the CV tailor', artefact: 'tailored_cv' },
      { at: '0:41', kind: 'stage', text: 'Write the cover letter started' },
    ],
  },
  {
    completed: 5,
    current: 'render',
    word: 'Running',
    summary: 'The cover letter passed its checks. The application is being rendered.',
    entries: [
      { at: '0:56', kind: 'check', text: 'Letter traceability passed' },
      { at: '0:58', kind: 'check', text: 'Letter fact checker passed' },
      { at: '0:58', kind: 'artefact', text: 'Cover letter v1 written by the cover letter writer', artefact: 'cover_letter' },
      { at: '0:58', kind: 'stage', text: 'Render the application started' },
    ],
  },
  {
    completed: 6,
    current: 'review',
    word: 'Waiting for you',
    summary: 'The application pack is ready. The run is waiting for you at Review and send it yourself.',
    entries: [
      { at: '0:59', kind: 'artefact', text: 'Application pack v1 rendered', artefact: 'application_pack' },
      { at: '0:59', kind: 'gate', text: 'Review and send it yourself is waiting for you' },
    ],
  },
  {
    completed: 7,
    current: 'track',
    word: 'Running',
    summary: 'You approved the application pack and marked it sent. The application is being tracked.',
    entries: [
      { at: '1:24', kind: 'gate', text: 'Approved by you', artefact: 'application_pack' },
      { at: '1:24', kind: 'stage', text: 'Track the application started, waiting for Mark sent' },
      { at: '1:31', kind: 'input', text: 'Mark sent v1 supplied: sent through the careers site', artefact: 'submission' },
    ],
  },
  {
    completed: 8,
    current: null,
    word: 'Done',
    summary: 'The application is tracked. The run is done.',
    entries: [
      { at: '1:31', kind: 'artefact', text: 'Application record v1 written by the tracking rule', artefact: 'application_record' },
      { at: '1:31', kind: 'run', text: 'Run done' },
    ],
  },
]

/** The step at which the replay stops for the gate (the gate's own step: its stage is waiting). */
export const GATE_STEP_INDEX = demoSteps.findIndex((s) => s.word === 'Waiting for you')

/** The careers pack's stages, for the graph (n = 8 in §4.126). */
export const demoStages = jobApplicationStages

export const timelineKindLabels: Record<TimelineKind, string> = {
  run: 'Run',
  stage: 'Stage',
  agent: 'Agent',
  check: 'Check',
  artefact: 'Artefact',
  gate: 'Gate',
  input: 'Input',
}

/**
 * The gate card (FR-567's layout): what is decided, and what each choice does, from the definition: the review stage
 * approves application_pack, and on_reject sends the run to tailor with max_iterations 4 (the first tailoring plus
 * three rejections; a fourth rejection fails the run).
 */
export const demoGate = {
  title: 'Review and send it yourself',
  decidesOn: 'Application pack v1',
  open: 'Open the application pack',
  approve: 'Approve',
  reject: 'Reject',
  approveDoes: 'Locks Application pack v1 and starts Track the application, which waits for you to mark the application sent. Tevrin sends nothing.',
  rejectDoes:
    'Sends the run back to Tailor the CV with your comment, so the CV, the cover letter and the application pack are made again. A fourth rejection ends the run as failed.',
  rejected: {
    title: 'This is what Reject does',
    body: 'In a real run, the run goes back to Tailor the CV, and the CV tailor and the cover letter writer try again with your comment. This sample replays the approved path only.',
    approveAgain: 'Approve instead',
  },
  decided: 'Approved by you',
  why: {
    toggle: 'Why',
    madeBy: { label: 'Made by', value: 'Render step (careers.render-application), from the checked CV and cover letter' },
    inputs: { label: 'Inputs used', value: ['Tailored CV v1', 'Cover letter v1', 'Contact details v1', 'Job v1', 'Fit v1'] },
    checks: {
      label: 'Checks',
      value: ['CV traceability: passed', 'CV fact checker: passed', 'Letter traceability: passed', 'Letter fact checker: passed'],
    },
  },
} as const

/** Page copy (FR-561). Nothing says the run is live: it is a replay of example data. */
export const demoCopy = {
  notice: 'A sample run with example data. No account needed.',
  lead: 'Replay one job-application run: agents read the posting, score the fit, tailor the CV and write the cover letter, then the run stops for you to decide.',
  pipeline: 'Job application',
  runName: 'Sample run · example data',
  approvalMode: 'Approval mode: Advisory',
  currentStage: 'Current stage',
  noStage: 'None, the run is done',
  play: 'Play',
  pause: 'Pause',
  next: 'Next step',
  restart: 'Play again',
  stepOf: (step: number, total: number) => `Step ${String(step)} of ${String(total)}`,
  atGate: 'The replay stopped at the gate. Decide below.',
  graph: 'Run graph',
  timeline: 'Timeline',
  artefacts: 'Artefacts',
  artefactsHint: 'Open any artefact the run has made so far.',
  noArtefact: 'Choose an artefact to open it.',
  version: 'v1',
  by: 'By',
  openingPack: 'Opening the application pack…',
  end: { title: 'That’s a Tevrin run.', second: 'Build your own.', getStarted: 'Get started', docs: 'Read the docs' },
  stageWords: { pending: 'Not started', running: 'Running', waiting: 'Waiting for you', done: 'Done', approved: 'Approved' },
} as const
