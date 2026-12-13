import type { NavLink } from './site-nav'

/**
 * FR-562 (D-1.0.0-95): `/pricing`. Tevrin is free while in preview: no billing, prices or plans. It quotes only the
 * limits that exist today, with their real values from SPEC §4.113 (consumer API) and §4.103 (packs and imports). Each
 * `value` is checked against the backend's constants by pricing.test.ts (ConsumerLimitOptions, AppRunRules, PackLimits,
 * PackArchive), so the page can't drift from the code.
 */
export const pricingIntro = {
  eyebrow: 'Pricing',
  lead: 'Every feature is included, and there’s no billing. You bring your own LLM provider key.',
} as const

export const included = {
  title: 'What’s included',
  lead: 'Every feature on the product pages, for every account.',
  links: [
    { label: 'Tevrin Engine', href: '/product/engine' },
    { label: 'Official packs', href: '/product/packs' },
    { label: 'Marketplace', href: '/product/marketplace' },
    { label: 'Developer apps', href: '/product/developers' },
    { label: 'Tevrin Build', href: '/product/build' },
  ] satisfies readonly NavLink[],
} as const

export const youBring = {
  title: 'What you bring',
  items: [
    'An LLM provider key.',
    'LLM calls are billed by your provider, not by Tevrin.',
    'App runs use the app owner’s key, never the publisher’s.',
  ],
  /** D-1.0.0-98: the hosted service has no Fake provider (FR-157), so the way to see a run without a key is /demo. */
  demo: { before: 'To see a run before you add a key, ', link: { label: 'play the sample run', href: '/demo' } satisfies NavLink, after: '.' },
} as const

export interface PricingLimit {
  /** Matched to its backend constant in pricing.test.ts. */
  id:
    | 'requestsPerMinute'
    | 'activeRunsPerApp'
    | 'runStartsPerAppPerDay'
    | 'idempotencyHours'
    | 'agents'
    | 'artifactTemplates'
    | 'tools'
    | 'rules'
    | 'ruleChecks'
    | 'ruleExamples'
    | 'ruleExamplesKb'
    | 'secrets'
    | 'flows'
    | 'pipelines'
    | 'nodesPerPipeline'
    | 'promptCharacters'
    | 'schemaKb'
    | 'canvasKb'
    | 'importZipMb'
    | 'importEntries'
    | 'importEntryMb'
    | 'importTotalMb'
  /** The value in the unit the text uses. */
  value: number
  /** What it limits, with the value written out. */
  text: string
}

export interface PricingLimitGroup {
  id: string
  title: string
  /** The SPEC section the values come from. */
  source: '§4.113' | '§4.103'
  lead: string
  limits: readonly PricingLimit[]
}

export const limitsHeading = {
  title: 'The limits that apply today',
  lead: 'These are the limits Tevrin enforces now. Going over one gives a clear error that names the limit.',
} as const

export const limitGroups: readonly PricingLimitGroup[] = [
  {
    id: 'consumer-api-limits',
    title: 'Consumer API, per developer app',
    source: '§4.113',
    lead: 'Over a rate limit or a quota, the API answers 429 with Retry-After.',
    limits: [
      { id: 'requestsPerMinute', value: 120, text: '120 requests per minute across /v1' },
      { id: 'activeRunsPerApp', value: 10, text: '10 active runs at once' },
      { id: 'runStartsPerAppPerDay', value: 1000, text: '1,000 run starts per day (UTC)' },
      { id: 'idempotencyHours', value: 24, text: 'Idempotency keys remembered for 24 hours' },
    ],
  },
  {
    id: 'pack-limits',
    title: 'Packs, per pack',
    source: '§4.103',
    lead: 'Over a limit, the change is refused with LIMIT_EXCEEDED, naming the limit.',
    limits: [
      { id: 'agents', value: 30, text: '30 agents' },
      { id: 'artifactTemplates', value: 50, text: '50 artefact templates' },
      { id: 'tools', value: 20, text: '20 tools' },
      { id: 'rules', value: 60, text: '60 rules' },
      { id: 'ruleChecks', value: 20, text: '20 checks per rule' },
      { id: 'ruleExamples', value: 20, text: '20 examples per rule' },
      { id: 'ruleExamplesKb', value: 256, text: '256 KB of examples per rule' },
      { id: 'secrets', value: 20, text: '20 secrets' },
      { id: 'flows', value: 20, text: '20 communication flows' },
      { id: 'pipelines', value: 5, text: '5 pipelines' },
      { id: 'nodesPerPipeline', value: 60, text: '60 nodes per pipeline' },
      { id: 'promptCharacters', value: 60000, text: '60,000 characters per prompt' },
      { id: 'schemaKb', value: 100, text: '100 KB per schema' },
      { id: 'canvasKb', value: 500, text: '500 KB per canvas document' },
    ],
  },
  {
    id: 'upload-limits',
    title: 'Pack uploads',
    source: '§4.103',
    lead: 'An upload over a limit is refused with every problem listed, and nothing is changed.',
    limits: [
      { id: 'importZipMb', value: 5, text: 'A zip of up to 5 MB' },
      { id: 'importEntries', value: 200, text: 'Up to 200 files' },
      { id: 'importEntryMb', value: 2, text: '2 MB per file, uncompressed' },
      { id: 'importTotalMb', value: 20, text: '20 MB in total, uncompressed' },
    ],
  },
]

/** Q17 (assumed until Ben confirms): the sentence as the spec writes it. */
export const afterPreview = {
  title: 'After preview',
  body: 'When preview ends, we’ll publish pricing at least 30 days before anything changes.',
} as const
