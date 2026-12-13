/**
 * FR-220, FR-543: fixture data for the Tevrin Engine product previews (static, no API calls). A made-up user pack,
 * "Support replies", shown as the app would show it, with plain-English stage titles. Captions are each preview's
 * text alternative.
 */
export type PreviewStageState = 'done' | 'active' | 'waiting' | 'pending'

export interface PreviewStage {
  title: string
  /** The agent's role, a tool or a rule doing the work. */
  by: string
  kind: 'agent' | 'tool' | 'rule' | 'gate'
  state: PreviewStageState
}

export const previewPack = {
  name: 'Support replies',
  version: '1.2.0',
  run: 'Run 14',
} as const

export const previewStages: readonly PreviewStage[] = [
  { title: 'Read the ticket', by: 'Triage agent', kind: 'agent', state: 'done' },
  { title: 'Look up the order', by: 'get-order (read)', kind: 'tool', state: 'done' },
  { title: 'Draft a reply', by: 'Reply writer', kind: 'agent', state: 'done' },
  { title: 'Check the reply', by: 'reply-checks', kind: 'rule', state: 'done' },
  { title: 'Approve the reply', by: 'Waiting for you', kind: 'gate', state: 'waiting' },
  { title: 'Send the reply', by: 'send-reply (write)', kind: 'tool', state: 'pending' },
]

export const previewTools: readonly { key: string; method: string; host: string; tier: 'read' | 'write' | 'destructive' }[] = [
  { key: 'get-order', method: 'GET', host: 'api.example.com', tier: 'read' },
  { key: 'send-reply', method: 'POST', host: 'api.example.com', tier: 'write' },
  { key: 'close-ticket', method: 'DELETE', host: 'api.example.com', tier: 'destructive' },
]

export const previewRule = {
  key: 'reply-checks',
  type: 'Check',
  checks: [
    { id: 'R1', text: 'The reply names the order number', passed: true },
    { id: 'R2', text: 'Every refund amount is in the order', passed: false, finding: 'R2: "£45.00" isn’t in the order' },
    { id: 'R3', text: 'The reply is under 1,200 characters', passed: true },
  ],
  formula: 'length(reply.body) <= 1200',
} as const

export const previewTriggers: readonly { kind: string; detail: string }[] = [
  { kind: 'Schedule', detail: '0 9 * * 1 · every Monday at 09:00' },
  { kind: 'Webhook', detail: 'Signed with HMAC-SHA256 · secret rotated 3 days ago' },
]

export const previewListing = {
  title: 'Support replies',
  slug: 'acme-support-replies',
  summary: 'Drafts a reply to a support ticket from the order, checks it, and waits for your approval before sending.',
  visibility: 'Private',
  invites: '12 invited',
  versions: [
    { version: '1.2.0', notes: 'Checks refund amounts against the order.' },
    { version: '1.1.0', notes: 'Adds the close-ticket tool.' },
  ],
  hosts: 'Calls api.example.com',
} as const

/** The app preview's two requests, side by side (placeholder values only, no real secret). */
export const previewAppRequests = {
  token: ['POST /connect/token', 'grant_type=client_credentials', 'scope=pack:acme-support-replies'],
  run: ['POST /v1/workflows/acme-support-replies/runs', 'Idempotency-Key: ticket-4821', '{ "pipeline": "reply", "subject": "customer-77" }'],
} as const

export const previewModes = ['Strict', 'Advisory', 'Autonomous'] as const

export const engineCaptions = {
  canvas: 'Preview: the Support replies pipeline on the canvas, with a gate before the reply is sent.',
  tools: 'Preview: a pack’s HTTP tools with their tiers. The destructive one needs an approval.',
  rules: 'Preview: a check rule with one failed check and its finding.',
  run: 'Preview: a run waiting at the Approve the reply gate.',
  gates: 'Preview: a gate waiting for your decision, and the run’s approval mode.',
  triggers: 'Preview: a run started on a schedule and from a signed webhook.',
  listing: 'Preview: a private marketplace listing with two versions.',
  app: 'Preview: a token request and a run start, side by side.',
} as const

export const engineLabels = {
  stageStates: { done: 'Done', active: 'Running', waiting: 'Waiting for you', pending: 'Pending' },
  tiers: { read: 'Read', write: 'Write', destructive: 'Destructive' },
  approvalNeeded: 'Needs approval',
  passed: 'Passed',
  failed: 'Failed',
  approve: 'Approve',
  reject: 'Reject',
  approvalMode: 'Approval mode',
  gateTitle: 'Approve the reply',
  gateArtefact: 'Reply draft v2',
  gateNext: 'Approve starts Send the reply. Reject sends it back to Draft a reply.',
  tokenTitle: 'Get a token',
  runTitle: 'Start a run',
} as const
