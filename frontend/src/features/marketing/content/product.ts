import type { MarketingPath } from './pages'
import { docsUrl, type NavLink } from './site-nav'

/**
 * FR-543, FR-541, §7.1 coverage: the product pages' shared shape and the `/product` overview. Every feature in the
 * coverage table has an anchored section on one page, with a docs link. The pages' own sections are in
 * product-engine.ts, product-share.ts and product-build.ts; the packs in packs.ts.
 */

/** The static product previews (FR-220; components/previews). Each is drawn dark in both site themes (§7.3). */
export type ProductPreview =
  | 'canvas'
  | 'tools'
  | 'rules'
  | 'run'
  | 'gates'
  | 'triggers'
  | 'listing'
  | 'app'
  | 'lifecycle'
  | 'artifacts'
  | 'deployments'
  | 'agent-runs'

export interface FeatureSection {
  /** The anchor (`/product/engine#<id>`). */
  id: string
  eyebrow?: string
  title: string
  /** FR-555: the muted second line of the h2. */
  second?: string
  /** One to three short paragraphs. */
  body: readonly string[]
  bullets: readonly string[]
  /** The docs page for this feature (FR-543). */
  docs: NavLink
  preview?: ProductPreview
}

export interface ProductPageContent {
  path: MarketingPath
  eyebrow: string
  title: string
  second?: string
  lead: string
  sections: readonly FeatureSection[]
}

/** A docs link with its label. */
export function docs(label: string, path: string): NavLink {
  return { label, href: docsUrl(path), external: true }
}

/** `/product`: a card per area. */
export interface ProductArea {
  part: 'Tevrin Engine' | 'Tevrin Build'
  title: string
  body: string
  href: MarketingPath
  /** The page's sections, as links under the card. */
  highlights: readonly string[]
}

export const productOverview = {
  eyebrow: 'Product',
  title: 'Tevrin Engine and Tevrin Build',
  second: 'Agents do the work. You decide at the gates.',
  lead: 'Tevrin Engine runs the workflows you design, share and call from your own apps. Tevrin Build runs the software development lifecycle, from idea to release.',
  engineTitle: 'Tevrin Engine',
  engineLead: 'Design, run, share and integrate agent workflows. No repository needed.',
  buildTitle: 'Tevrin Build',
  buildLead: 'Take an idea to a released version of your software, with a gate between each phase.',
} as const

export const productAreas: readonly ProductArea[] = [
  {
    part: 'Tevrin Engine',
    title: 'Workflows and runs',
    body: 'Build a pack of agents, tools and rules on a canvas, then run it with gates where you decide.',
    href: '/product/engine',
    highlights: ['Engine projects', 'Workflow builder', 'HTTP tools', 'Rules', 'Runs', 'Gates', 'Schedules and webhooks'],
  },
  {
    part: 'Tevrin Engine',
    title: 'Official packs',
    body: 'Five ready-made workflows, from job applications to a forecasting desk. Start an engine project from one.',
    href: '/product/packs',
    highlights: ['Job applications', 'Impulse coaching', 'Content studio', 'Forecasting desk', 'Market research desk'],
  },
  {
    part: 'Tevrin Engine',
    title: 'Marketplace',
    body: 'Publish a version of your pack for everyone, or privately for the people you invite.',
    href: '/product/marketplace',
    highlights: ['Versions', 'Public and private listings', 'Invites', 'Withdraw and block'],
  },
  {
    part: 'Tevrin Engine',
    title: 'Developer apps',
    body: 'Run workflows from your own software with OAuth client credentials and the consumer API.',
    href: '/product/developers',
    highlights: ['Client credentials', 'Scopes per workflow', 'Consumer API', 'Webhooks'],
  },
  {
    part: 'Tevrin Build',
    title: 'The software lifecycle',
    body: 'Refinement to release, with versioned artefacts, rollback, review and your Git host.',
    href: '/product/build',
    highlights: ['Lifecycle and gates', 'Versioned artefacts', 'Review and releases', 'Git hosts and deployments'],
  },
]

/** §7.1 coverage: Platform → `/product#platform`. */
export const platformSection: FeatureSection = {
  id: 'platform',
  eyebrow: 'Platform',
  title: 'Shared by both parts',
  second: 'Models, notifications, connections and tokens.',
  body: [
    'Every agent call goes through one provider abstraction. Choose the provider and model per project, with your own key.',
    'Tevrin tells the people who need to act, and your scripts can call the same API the web app uses.',
  ],
  bullets: [
    'LLM providers: Anthropic, OpenAI, Google Gemini, xAI Grok, Mistral and OpenRouter, plus a Fake provider for tests and development',
    'Notifications in the app, by email, in Slack or Microsoft Teams, and as signed webhooks',
    'Connections: your own LLM, Git host, tracker and platform keys, checked and stored encrypted',
    'Personal access tokens for scripts, revocable at any time',
  ],
  docs: docs('LLM providers guide', 'guides/llm-providers/'),
  preview: 'agent-runs',
}

/** The closing call to action on every product page (FR-543). */
export const productCta = {
  title: 'Build your first workflow',
  second: 'Free while in preview.',
  getStarted: 'Get started',
  docs: 'Read the docs',
} as const
