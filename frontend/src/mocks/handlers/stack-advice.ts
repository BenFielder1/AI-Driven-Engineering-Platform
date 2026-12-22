import type { Schemas } from '../../api/client'
import type { StackProfileDocument } from '../../features/analysis/stack-profile-format'
import { githubDb } from './github'
import { platformDb } from './platform-connections'
import { repoVcsOfProject, type StoredProject } from './projects'
import { stackCatalog } from './stack-catalog'

/** FR-642–FR-644: the Stack Advisor's recommendation as stored with the profile, and as GET /analysis shows it. */

type Advice = Schemas['StackAdviceDto']
type AdviceLayer = Schemas['StackAdviceLayerDto']
type Provider = Schemas['StackAdviceProviderDto']

interface Pick {
  option: string
  reason: string
  alternatives?: { option: string; reason: string }[]
}

export interface StoredAdvice {
  fits: boolean
  summary: string
  /** Per choice id; empty when nothing fits. */
  picks: Record<string, Pick>
  uncovered: Schemas['StackAdviceGapDto'][]
  differentStack: string | null
}

export const sampleAdvice = (overrides: Partial<StoredAdvice> = {}): StoredAdvice => ({
  fits: true,
  summary: 'A React single-page app with an ASP.NET Core API and PostgreSQL suits the idea.',
  picks: {
    frontend: {
      option: 'fe-react-vite',
      reason: 'The app is behind a sign-in, so it needs no server rendering.',
      alternatives: [{ option: 'fe-vue', reason: 'A smaller API to learn.' }],
    },
    backend: { option: 'be-aspnet', reason: 'The idea asks for a .NET API.' },
    data: { option: 'data-efcore-postgres', reason: 'The data is relational.' },
    frontendHost: {
      option: 'deploy-vercel',
      reason: 'It runs the frontend with previews for each branch.',
      alternatives: [{ option: 'deploy-netlify', reason: 'It has previews too.' }],
    },
    backendHost: { option: 'deploy-render', reason: 'It runs the API as a container.' },
    databaseHost: { option: 'render-postgres', reason: 'It sits beside the API.' },
  },
  uncovered: [],
  differentStack: null,
  ...overrides,
})

/** §4.138 rule 5: nothing in the catalog fits. */
export const nothingFitsAdvice = (): StoredAdvice =>
  sampleAdvice({
    fits: false,
    summary: 'The idea describes firmware for a sensor. The catalog has web stacks only, so nothing in it fits.',
    picks: {},
    uncovered: [{ part: 'Device firmware', note: 'No catalog option builds or ships firmware.' }],
  })

const layer = (option: string | null, status: StackProfileDocument['layers']['frontend']['status']) => ({
  option,
  path: null,
  mode: null,
  status,
  confidence: null,
  technology: null,
  evidence: [],
  candidates: [],
})

/** The profile the server writes from a recommendation: its choices, or every layer undecided when nothing fits. */
export function adviceProfile(advice: StoredAdvice): StackProfileDocument {
  const of = (id: string) => {
    const option = advice.picks[id]?.option
    return option === undefined ? layer(null, 'unknown') : option === 'none' ? layer(null, 'none') : layer(option, 'inferred')
  }
  const host = (id: string) => {
    const option = advice.picks[id]?.option
    return option === undefined || option === 'none' ? null : option
  }
  return {
    schemaVersion: 1,
    baseCommitSha: null,
    generalist: false,
    structure: [],
    questions: advice.fits ? [] : ['frontend', 'backend', 'data'].map((l) => ({ layer: l, text: `Which ${l} should the project use?` })),
    layers: { frontend: of('frontend'), backend: of('backend'), data: of('data'), vcs: layer('vcs-github', 'fixed') },
    hosts: {
      frontendHost: host('frontendHost'),
      backendHost: host('backendHost'),
      databaseHost: host('databaseHost'),
      local: 'compose',
      originModel: 'cross-origin',
      separateParts: [],
      detected: [],
    },
  }
}

const platform = (provider: string, label: string): Provider => ({ provider, label, kind: 'platform' })
const providers: Readonly<Record<string, Provider>> = {
  'deploy-vercel': platform('vercel', 'Vercel'),
  'deploy-netlify': platform('netlify', 'Netlify'),
  'deploy-render': platform('render', 'Render'),
  'render-postgres': platform('render', 'Render'),
  'deploy-railway': platform('railway', 'Railway'),
  'railway-postgres': platform('railway', 'Railway'),
  supabase: platform('supabase', 'Supabase'),
  'vcs-github': { provider: 'github', label: 'GitHub', kind: 'git' },
}

const isConnected = (p: Provider) =>
  p.kind === 'git' ? Object.keys(githubDb.connections).length > 0 : platformDb.connections.some((c) => c.provider === p.provider && c.status === 'valid')

const shown = ['frontend', 'backend', 'data', 'vcs', 'frontendHost', 'backendHost', 'databaseHost']

function currentOption(id: string, doc: StackProfileDocument): string | null {
  switch (id) {
    case 'frontendHost':
    case 'backendHost':
    case 'databaseHost':
      return doc.hosts[id] ?? 'none'
    case 'frontend':
    case 'backend':
    case 'data':
    case 'vcs':
      return doc.layers[id].status === 'none' ? 'none' : doc.layers[id].option
    default:
      return null
  }
}

/** Mirrors StackAdviceView.Of: the connections are read now, and a repository without a host needs none. */
export function adviceDto(p: StoredProject, doc: StackProfileDocument, advice: StoredAdvice): Advice {
  const layers = shown.map((id): AdviceLayer => {
    const choice = stackCatalog.choices.find((c) => c.id === id)
    const label = (option: string | null) => (option === null ? null : (choice?.options.find((o) => o.id === option)?.name ?? option))
    const pick = advice.picks[id]
    const option = currentOption(id, doc)
    const changed = pick !== undefined && pick.option !== option
    const provider = id === 'vcs' && repoVcsOfProject(p) === null ? null : (providers[option ?? ''] ?? null)
    return {
      layer: id,
      layerLabel: choice?.name ?? id,
      option,
      label: label(option),
      recommendedOption: pick?.option ?? null,
      recommendedLabel: label(pick?.option ?? null),
      changed,
      reason: (changed ? pick.alternatives?.find((a) => a.option === option)?.reason : pick?.reason) ?? null,
      alternatives: (pick?.alternatives ?? []).map((a) => ({ ...a, label: label(a.option) ?? a.option })),
      connection: provider === null ? 'not_needed' : isConnected(provider) ? 'connected' : 'needs_connection',
      provider,
    }
  })
  const missing = layers.flatMap((l) => (l.connection === 'needs_connection' && l.provider ? [l.provider] : []))
  return {
    fits: advice.fits,
    summary: advice.summary,
    layers,
    uncovered: advice.uncovered,
    differentStack: missing.some((m) => m.kind === 'platform') ? advice.differentStack : null,
    missingConnections: missing.filter((m, i) => missing.findIndex((x) => x.provider === m.provider) === i),
  }
}
