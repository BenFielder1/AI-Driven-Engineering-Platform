import { HEADLINE_SECOND } from '../../../components/brand-geometry'
import { changelog } from './changelog'
import { integrationGroups, type IntegrationGroup } from './integrations'
import { officialPacks } from './packs'
import type { MarketingPath } from './pages'
import type { NavLink } from './site-nav'

/**
 * FR-542 (D-1.0.0-94): the home page's nine sections, in order, each answering one visitor question. Copy comes from
 * §7.1 (the hero) and the shipped 1.0.0 features (SPEC §3); lists shared with other pages (packs, integrations,
 * changelog, FAQ, lifecycle) come from their own modules. FR-560: the proof strip's numbers are computed here from
 * committed content, never typed in. FR-545: no self-hosting copy and no repository link.
 */

/** The section ids, in order (FR-542). */
export const homeSectionIds = ['hero', 'proof', 'workflow', 'packs', 'control', 'developers', 'build', 'changes', 'closing'] as const

export type HomeSectionId = (typeof homeSectionIds)[number]

/** §7.1 hero copy (D-1.0.0-93). The headline is TAGLINE (pages.ts); the second line is FR-555's muted line. */
export const hero = {
  second: HEADLINE_SECOND,
  subhead:
    'Tevrin Engine runs agents, tools and rules as pipelines you design on a canvas. Every run stops at your gates, keeps versioned artefacts, and can be called from your own apps. Free while in preview.',
  getStarted: 'Get started',
  runSample: 'Run a sample',
  docs: 'Read the docs',
} as const

export const FREE_WHILE_IN_PREVIEW = 'Free while in preview'

// ── Works with (FR-542 §1) ──────────────────────────────────────────────────────────────────────────────────────────

/** The groups the strip shows, in FR-542's order: LLM providers, Git hosts, trackers, deploy platforms, market data. */
const WORKS_WITH_GROUPS: readonly { id: IntegrationGroup['id']; label: string; skip?: readonly string[] }[] = [
  // The Fake provider is for tests and development, not a provider a visitor uses (D-1.0.0-98).
  { id: 'llm-providers', label: 'Models', skip: ['Fake provider'] },
  // Local Git is a test repository on the server, not a host a visitor connects.
  { id: 'git-hosts', label: 'Git hosts', skip: ['Local Git'] },
  { id: 'issue-trackers', label: 'Trackers', skip: ['GitHub Issues', 'GitLab Issues'] },
  { id: 'deployment-platforms', label: 'Deploy' },
  { id: 'market-data', label: 'Market data' },
]

export interface WorksWithGroup {
  label: string
  names: readonly string[]
}

/** FR-542: the "Works with" strip under the hero, as text marks (names, not logos), from the integrations content. */
export const worksWithGroups: readonly WorksWithGroup[] = WORKS_WITH_GROUPS.map(({ id, label, skip = [] }) => ({
  label,
  names: (integrationGroups.find((g) => g.id === id)?.items ?? []).map((i) => i.name).filter((name) => !skip.includes(name)),
}))

export const worksWithCopy = {
  title: 'Works with',
  all: 'See all integrations',
} as const

// ── Proof (FR-560) ──────────────────────────────────────────────────────────────────────────────────────────────────

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'] as const

/** "October 2026" from an ISO date (fixed English month names, so the server and the browser agree). */
export function monthYear(isoDate: string): string {
  const [year = '', month = '1'] = isoDate.split('-')
  return `${MONTHS[Number(month) - 1] ?? ''} ${year}`
}

/**
 * The released versions: changelog entries with a date. The version being built (date null, "In preview") isn't a
 * release yet, so it doesn't count.
 */
export const releasedVersions = changelog.filter((e): e is typeof e & { date: string } => e.date !== null)

/** The first release's date (the oldest dated entry). */
export const firstReleaseDate = releasedVersions.map((e) => e.date).sort()[0] ?? ''

/**
 * The LLM providers a visitor can use: the integrations content's LLM providers without the Fake provider, which is for
 * tests and development and is off on the hosted service (FR-157, D-1.0.0-98).
 */
export const usableLlmProviders = (integrationGroups.find((g) => g.id === 'llm-providers')?.items ?? []).filter(
  (i) => !('generic' in i.icon && i.icon.generic === 'fake'),
)

export interface ProofItem {
  text: string
  /** Where the fact comes from, or where to act on it. */
  href: MarketingPath
}

export const proofHeading = 'Tevrin today'

/** FR-560: facts computed from committed content; no customer logos, quotes or invented numbers (D-1.0.0-94). */
export const proofItems: readonly ProofItem[] = [
  { text: `${String(officialPacks.length)} official packs`, href: '/product/packs' },
  { text: `${String(releasedVersions.length)} releases since ${monthYear(firstReleaseDate)}`, href: '/changelog' },
  { text: `${String(usableLlmProviders.length)} LLM providers`, href: '/integrations' },
  { text: 'A sample run you can play without an account', href: '/demo' },
  { text: FREE_WHILE_IN_PREVIEW, href: '/pricing' },
]

// ── Section headings ────────────────────────────────────────────────────────────────────────────────────────────────

export interface HomeHeading {
  eyebrow?: string
  title: string
  second?: string
  lead?: string
}

export const homeHeadings = {
  workflow: {
    eyebrow: 'Tevrin Engine',
    title: 'Design it, add rules, run it.',
    second: 'One workflow, from the canvas to your gate.',
  },
  packs: {
    eyebrow: 'Official packs',
    title: 'Five jobs, ready to run.',
    second: 'Each one names its agents and where you decide.',
  },
  control: {
    eyebrow: 'Governed by design',
    title: 'Agents do the work. You keep control.',
    second: 'Gates, versions and a record of every decision.',
    lead: 'Control is the point of Tevrin, not a setting you find later.',
  },
  developers: {
    eyebrow: 'Share and integrate',
    title: 'Share a workflow, or call it from your app.',
    second: 'The marketplace, developer apps and a consumer API.',
  },
  build: {
    eyebrow: 'Tevrin Build',
    title: 'From idea to release.',
    second: 'Six phases, with a gate between each.',
    lead: 'Tevrin Build runs the software development lifecycle on your repository: an agent and an artefact per phase, and your approval before the next.',
  },
  changes: {
    eyebrow: 'Changelog',
    title: 'Latest changes',
    second: 'Every version dated and documented.',
  },
  faq: { eyebrow: 'FAQ', title: 'Questions, answered' },
  closing: { title: 'Build your first workflow' },
} as const satisfies Record<string, HomeHeading>

export const homeLinks = {
  changelog: 'Full changelog',
  faq: 'All questions',
  build: 'Explore Tevrin Build',
  security: 'How Tevrin keeps it safe',
  gates: 'Gates and approval modes',
  developers: 'Developer apps',
  marketplace: 'The marketplace',
} as const

// ── Design, add rules, run (FR-542 §3) ──────────────────────────────────────────────────────────────────────────────

export interface WorkflowTab {
  id: 'design' | 'rules' | 'run'
  label: string
  title: string
  body: string
  bullets: readonly string[]
  /** The dark preview (components/previews/engine-previews.tsx). */
  preview: 'canvas' | 'rules' | 'run'
  link: NavLink
}

export const workflowTabs: readonly WorkflowTab[] = [
  {
    id: 'design',
    label: 'Design',
    title: 'Draw the pipeline on a canvas',
    body: 'Add agents with their roles and prompts, artefact templates in JSON or Markdown, and HTTP tools. Wire them into stages, with gates where a person decides.',
    bullets: ['Agents as roles, each with its model and tools', 'Artefact templates in JSON or Markdown', 'HTTP tools with read, write and destructive tiers', 'Communication flows between agents'],
    preview: 'canvas',
    link: { label: 'The workflow builder', href: '/product/engine', hash: 'builder' },
  },
  {
    id: 'rules',
    label: 'Rules',
    title: 'Check the work with rules',
    body: 'Rules check an artefact before anyone sees it, compute values with formulas, and read data sources. A failed check sends the work back with its findings.',
    bullets: ['Checks with a finding per failure', 'Computations and formulas', 'Read-only data sources', 'Examples that run on every validation'],
    preview: 'rules',
    link: { label: 'Rules and formulas', href: '/product/engine', hash: 'rules' },
  },
  {
    id: 'run',
    label: 'Run',
    title: 'Watch the run and decide',
    body: 'Each run is drawn as its pipeline, with live status and a timeline. It stops at your gates, keeps every artefact version, and can be replayed.',
    bullets: ['The run graph with live status', 'The timeline, gates and artefacts', 'Replay and prompt comparison', 'Schedules and signed webhooks'],
    preview: 'run',
    link: { label: 'Runs, gates and triggers', href: '/product/engine', hash: 'runs' },
  },
]

// ── Official packs (FR-542 §4) ──────────────────────────────────────────────────────────────────────────────────────

export const packCardLabels = {
  agents: 'Agents',
  decides: 'Where you decide',
  noGate: 'No approval gate',
  link: (name: string) => `The ${name} pack`,
} as const

// ── Governed by design (FR-542 §5) ──────────────────────────────────────────────────────────────────────────────────

export interface ControlCard {
  title: string
  body: string
  icon: 'gate' | 'versions' | 'undo' | 'audit' | 'isolation' | 'tools'
}

export const controlCards: readonly ControlCard[] = [
  {
    title: 'Gates and approval modes',
    body: 'A run stops at a gate until a person approves or rejects it. Strict, advisory or autonomous: the mode a run starts with sets which gates it stops at.',
    icon: 'gate',
  },
  { title: 'Versioned artefacts', body: 'Every artefact version is hashed, and a locked version never changes. New work is a new version, with a diff.', icon: 'versions' },
  { title: 'Rollback', body: 'In Tevrin Build, roll back to an earlier checkpoint. History is never rewritten.', icon: 'undo' },
  { title: 'Audit', body: 'Gate decisions, publishing, access changes and secret rotations are recorded with who and when.', icon: 'audit' },
  {
    title: 'Isolation',
    body: 'Publishers never see consumers’ runs, consumers never see prompts or tool secrets, and apps never see each other’s runs.',
    icon: 'isolation',
  },
  { title: 'HTTP tool approvals', body: 'Tools have a read, write or destructive tier, and a destructive call always waits for an approval.', icon: 'tools' },
]

// ── Share and integrate (FR-542 §6) ─────────────────────────────────────────────────────────────────────────────────

export const developersCopy = {
  marketplace: {
    title: 'Publish to the marketplace',
    body: 'Publish a workflow as a versioned pack. List it publicly, or privately for the people you invite by email.',
    href: '/product/marketplace' satisfies MarketingPath,
  },
  apps: {
    title: 'Run it from your app',
    body: 'Register a developer app for OAuth client credentials, start and read runs through the consumer API, and hear about them by webhook.',
    href: '/product/developers' satisfies MarketingPath,
  },
  setupPromptLead: 'Using a coding agent? Give it the setup prompt: the docs links and the steps, with no secrets in it.',
} as const

/** A token request and a run start, side by side (the integration guide's examples; placeholders, no real secret). */
export interface CommandSample {
  title: string
  /** Each line and its note (CommandBlock's shape). */
  commands: readonly { command: string; note: string }[]
}

export const developerRequests: { token: CommandSample; run: CommandSample } = {
  token: {
    title: 'Get a token',
    commands: [
      {
        command:
          'curl -X POST https://auth.tevrin.dev/connect/token -u "$CLIENT_ID:$CLIENT_SECRET" -d grant_type=client_credentials -d scope=pack:acme-triage',
        note: 'An access token for one workflow, valid for 30 minutes',
      },
    ],
  },
  run: {
    title: 'Start a run',
    commands: [
      {
        command:
          'curl -X POST https://api.tevrin.dev/v1/workflows/acme-triage/runs -H "Authorization: Bearer $TOKEN" -H "Idempotency-Key: ticket-4711" -H "Content-Type: application/json" -d \'{"pipeline":"acme-triage.triage","inputs":{"ticket":{"text":"The export button is broken"}}}\'',
        note: '201 with the run; the same key never starts it twice',
      },
    ],
  },
}

// ── Tevrin Build (FR-542 §7) ────────────────────────────────────────────────────────────────────────────────────────

const names = (id: IntegrationGroup['id'], skip: readonly string[] = []) =>
  (integrationGroups.find((g) => g.id === id)?.items ?? []).map((i) => i.name).filter((n) => !skip.includes(n))

export const buildIntegrations: readonly { label: string; names: readonly string[] }[] = [
  { label: 'Git hosts', names: names('git-hosts', ['Local Git']) },
  { label: 'Issue trackers', names: names('issue-trackers') },
  { label: 'Deployments', names: names('deployment-platforms') },
]
