import type { Schemas } from '../../api/client'

/**
 * FR-452 (1.0.0 PR 3): the user packs the mocks serve, one per blank or imported engine project. Each component carries
 * the `version` token the API checks (409 CONFLICT when stale). No imports from the project mocks, so the create handler
 * can make a pack without a cycle.
 */

export type MockAgent = Schemas['PackAgentDto']
export type MockTemplate = Schemas['PackArtifactTemplateDto']
export type MockFlow = Schemas['PackFlowDto']
export type MockPipeline = Schemas['UserPackPipelineDto']
export type MockTool = Schemas['PackToolDto']
/** FR-513: a stored rule; `diagnostics` and `usedBy` are worked out when it is read. */
export type MockRule = Omit<Schemas['PackRuleDto'], 'diagnostics' | 'usedBy'>
/** FR-514: what a test's run of a rule gives for some inputs (the mocks don't evaluate formulas). */
export type MockRuleRun = (inputs: unknown, definition: unknown) => Partial<Schemas['PackRuleTestResultDto']>
/**
 * FR-455: a stored secret. Never its value: only whether one is set and its last 4 characters, as the API keeps them, and
 * the hosts an Owner confirmed it may be sent to (`usedBy` and `unconfirmedHosts` are worked out from the tools).
 */
export type MockSecret = Omit<Schemas['PackSecretDto'], 'usedBy' | 'unconfirmedHosts'>

/** What a `.zip` upload holds, registered per file name by a test (the mocks don't read zips). */
export interface MockZip {
  agents?: MockAgent[]
  artifacts?: MockTemplate[]
  tools?: MockTool[]
  rules?: MockRule[]
  flows?: MockFlow[]
  pipelines?: MockPipeline[]
  problems?: Schemas['PackImportProblemDto'][]
}

export interface StoredUserPack {
  id: string
  projectId: string
  title: string
  slug: string | null
  version: number
  agents: MockAgent[]
  artifacts: MockTemplate[]
  tools: MockTool[]
  rules: MockRule[]
  secrets: MockSecret[]
  flows: MockFlow[]
  pipelines: MockPipeline[]
  /** FR-466: pipelines (by key) that don't compile, so the draft list leaves them out. */
  broken: string[]
  /** FR-466: when set, starting a draft run answers 409 PACK_INVALID with these diagnostics. */
  diagnostics: string[]
  /**
   * FR-624: `own` for a pack of the project's own; `official` while an official pack's project follows it (the mocks keep
   * its content here, as the API reads it from the registry); `copy` once a first save made the project copy.
   */
  source: Schemas['PackSourceDto']
  /** FR-624: the official pack id (`careers`) followed or copied; `null` for an own pack. */
  origin: string | null
  /** FR-624: the copy banner's content (set by the first save, or by a test). */
  copy: Schemas['PackCopyDto'] | null
  /** FR-624, D-1.1.0-39: a first save answers 409 PACK_INVALID with these problems, and no copy is made. */
  copyProblems: string[]
  /** FR-626: summary fields a test sets (graphs, gates, rule words…) over the ones worked out from the components. */
  page: Partial<Schemas['PackPageDto']>
}

export const userPacksDb = {
  packs: [] as StoredUserPack[],
  zips: {} as Record<string, MockZip>,
  /** Each import request: the file names and whether it was confirmed. */
  imports: [] as { projectId: string; files: string[]; confirm: boolean }[],
  exports: 0,
  nextVersion: 100,
  /** Files a test uploads (`packFile`), read when jsdom sends multipart parts without their names and text. */
  staged: [] as { name: string; text: string }[],
  /** FR-457: each tool test request (the tool and its body), for the rate limit and the tests. */
  toolTests: [] as { projectId: string; key: string; body: Schemas['TestPackToolRequest'] }[],
  /** FR-457: what a test of a tool answers, by tool key (default: 200 with a small JSON body). */
  toolAnswers: {} as Record<string, Partial<Schemas['PackToolTestResultDto']>>,
  /** FR-514: each rule test request (who sent it and when, for the per-user rate limit) and its body. */
  ruleTests: [] as { projectId: string; userId: string; at: number; key: string; body: Schemas['TestPackRuleRequest'] }[],
  /** FR-514: how a rule "runs", by rule key (default: no findings); saved examples are checked with it too. */
  ruleRuns: {} as Record<string, MockRuleRun>,
  /** FR-622: `GET /api/packs/built-ins`. */
  builtIns: [] as Schemas['PackBuiltInDto'][],
  /** FR-624: each discard request (project and version sent). */
  discards: [] as { projectId: string; version: number }[],
}

export function resetUserPacksDb() {
  userPacksDb.packs = []
  userPacksDb.zips = {}
  userPacksDb.imports = []
  userPacksDb.exports = 0
  userPacksDb.nextVersion = 100
  userPacksDb.staged = []
  userPacksDb.toolTests = []
  userPacksDb.toolAnswers = {}
  userPacksDb.ruleTests = []
  userPacksDb.ruleRuns = {}
  userPacksDb.builtIns = []
  userPacksDb.discards = []
}

/** A fresh `xmin`-like token. */
export const nextVersion = () => ++userPacksDb.nextVersion

export const packOfProject = (projectId: string) => userPacksDb.packs.find((p) => p.projectId === projectId)

/** Creates a project's user pack (blank, or with components). */
export function createUserPack(
  projectId: string,
  init: { id: string; title: string } & Partial<
    Pick<StoredUserPack, 'agents' | 'artifacts' | 'tools' | 'rules' | 'secrets' | 'flows' | 'pipelines' | 'broken' | 'diagnostics' | 'source' | 'origin' | 'copy' | 'copyProblems' | 'page'>
  >,
): StoredUserPack {
  const pack: StoredUserPack = {
    source: 'own',
    origin: null,
    copy: null,
    copyProblems: [],
    page: {},
    agents: [],
    artifacts: [],
    tools: [],
    rules: [],
    secrets: [],
    flows: [],
    pipelines: [],
    broken: [],
    diagnostics: [],
    ...init,
    projectId,
    slug: null,
    version: nextVersion(),
  }
  userPacksDb.packs.push(pack)
  return pack
}

/** Fixture components (the backend's UserPackFixture shape). */
export const fixtures = {
  agent: (key: string, overrides: Partial<MockAgent> = {}): MockAgent => ({
    key,
    title: `${key.charAt(0).toUpperCase()}${key.slice(1)}`,
    description: '',
    prompt: `Write from {{BRIEF}}.\n<!-- user -->\nNotes: {{NOTES?}}`,
    promptVersion: 1,
    model: null,
    tools: [],
    usedBy: [],
    llm: null,
    llmWarning: null,
    version: nextVersion(),
    ...overrides,
  }),
  template: (key: string, overrides: Partial<MockTemplate> = {}): MockTemplate => ({
    key,
    title: key,
    format: 'json',
    schema: { $schema: 'https://json-schema.org/draft/2020-12/schema', type: 'object', required: ['title'], properties: { title: { type: 'string' } } },
    skeleton: null,
    approval: 'required',
    cascade: 'downstream',
    input: false,
    scope: 'run',
    usedBy: [],
    version: nextVersion(),
    ...overrides,
  }),
  tool: (key: string, overrides: Partial<MockTool> = {}): MockTool => ({
    key,
    title: `${key.charAt(0).toUpperCase()}${key.slice(1)}`,
    description: 'Looks up a customer by id.',
    inputSchema: { type: 'object', required: ['id'], properties: { id: { type: 'string' } } },
    method: 'GET',
    url: 'https://api.acme.test/customers/{id}',
    headers: { Authorization: 'Bearer {{secret.CRM_TOKEN}}' },
    tier: 'read',
    secretNames: ['CRM_TOKEN'],
    usedByAgents: [],
    version: nextVersion(),
    ...overrides,
  }),
  secret: (name: string, overrides: Partial<MockSecret> = {}): MockSecret => ({
    name,
    description: null,
    providedBy: 'publisher',
    hasValue: true,
    last4: 'f9k2',
    updatedAt: '2026-12-01T10:00:00Z',
    confirmedHosts: ['api.acme.test'],
    ...overrides,
  }),
  /** FR-513: §4.119's `citations` check (S1 and S2), with an example expecting no findings. */
  rule: (key: string, overrides: Partial<MockRule> = {}): MockRule => ({
    key,
    type: 'check',
    title: `${key.charAt(0).toUpperCase()}${key.slice(1)}`,
    definition: {
      inputs: { script: 'output', notes: { artifact: 'research_notes' } },
      checks: [
        { id: 'S1', kind: 'each', over: 'script.lines', as: 'l', where: 'l.kind == "claim"', that: 'size(l.factIds) > 0', message: '{path} is a claim with no fact' },
        { id: 'S2', kind: 'references', over: 'script.lines', as: 'l', ids: 'l.factIds', in: 'notes.facts.map(f, f.id)', message: "{path} cites {id}, which isn't in the research notes" },
      ],
    },
    examples: [{ name: 'grounded', inputs: { script: { lines: [{ kind: 'claim', text: 'Revenue grew 12% in 2025', factIds: ['f1'] }] }, notes: { facts: [{ id: 'f1' }] } }, findings: [] }],
    version: nextVersion(),
    ...overrides,
  }),
  flow: (key: string, overrides: Partial<MockFlow> = {}): MockFlow => ({
    key,
    title: key,
    kind: 'ensemble',
    config: { agents: ['writer', 'editor'], aggregator: 'judge' },
    usedBy: [],
    version: nextVersion(),
    ...overrides,
  }),
  pipeline: (key: string, overrides: Partial<MockPipeline> = {}): MockPipeline => ({
    key,
    title: `${key.charAt(0).toUpperCase()}${key.slice(1)}`,
    mode: 'yaml',
    yaml: `pipeline: ${key}\nversion: 1\ntitle: ${key}\nstages:\n  - id: draft\n    agent: { key: writer, prompt: writer }\n    output: post_draft\n`,
    canvas: null,
    version: nextVersion(),
    ...overrides,
  }),
  /** FR-459: a canvas-mode pipeline holding `canvas` (§4.106's document by default: draft → review → done). */
  canvasPipeline: (key: string, canvas: unknown = reviewCanvas(), overrides: Partial<MockPipeline> = {}): MockPipeline => ({
    key,
    title: `${key.charAt(0).toUpperCase()}${key.slice(1)}`,
    mode: 'canvas',
    yaml: null,
    canvas,
    version: nextVersion(),
    ...overrides,
  }),
}

/** §4.106's example document: `draft` (agent writer) → `review` (gate approving post_draft) → `done`, and review → draft (reject). */
export const reviewCanvas = () => ({
  nodes: [
    { id: 'draft', type: 'agent', position: { x: 0, y: 0 }, data: { agent: 'writer', inputs: ['brief'], output: 'post_draft', validators: ['editor'], onInvalid: { retry: 3, then: 'escalate' }, veto: [], toolPolicy: 'read' } },
    { id: 'review', type: 'gate', position: { x: 280, y: 0 }, data: { gateType: 'post_approval', approves: 'post_draft', modes: ['strict'] } },
    { id: 'done', type: 'end', position: { x: 560, y: 0 }, data: { status: 'completed' } },
  ],
  edges: [
    { id: 'e_draft_review', source: 'draft', target: 'review', kind: 'success' },
    { id: 'e_review_done', source: 'review', target: 'done', kind: 'success' },
    { id: 'e_review_draft', source: 'review', target: 'draft', kind: 'reject' },
  ],
})
