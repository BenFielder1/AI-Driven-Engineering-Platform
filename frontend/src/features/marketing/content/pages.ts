/**
 * FR-221, FR-222, FR-546: the marketing routes, their metadata (title, description) and the sitemap. Pure data (no React), so
 * server layouts, the sitemap route and tests can import it. Titles: `<Page> · Tevrin`, and `Tevrin — <tagline>` for `/`.
 * FR-541: copy says "Tevrin Engine" and "Tevrin Build".
 */
import { HEADLINE } from '../../../components/brand-geometry'
import { marketingPaths } from '../../../lib/app-paths'

/** FR-546: the tagline is the §7.1 headline (D-1.0.0-93), as on og.png. */
export const TAGLINE = HEADLINE.join(' ')

export interface MarketingPage {
  path: MarketingPath
  /** Short name (eyebrow, page h1 fallback). */
  name: string
  /** The document title. */
  title: string
  description: string
}

/** The marketing routes in nav order (the list lives with the app's route table, src/lib/app-paths.ts). */
export const marketingPathList = marketingPaths

export type MarketingPath = (typeof marketingPathList)[number]

const page = (path: MarketingPath, name: string, description: string): MarketingPage => ({
  path,
  name,
  title: path === '/' ? `Tevrin — ${TAGLINE}` : `${name} · Tevrin`,
  description,
})

export const marketingPages: Record<MarketingPath, MarketingPage> = {
  '/': page(
    '/',
    'Home',
    'Tevrin Engine runs agents, tools and rules as pipelines you design on a canvas. Every run stops at your gates and keeps versioned artefacts. Free while in preview.',
  ),
  '/product': page(
    '/product',
    'Product',
    'Tevrin has two parts. Tevrin Engine runs the workflows you design, share and call from your apps. Tevrin Build runs the software development lifecycle.',
  ),
  '/product/engine': page(
    '/product/engine',
    'Tevrin Engine',
    'Design a workflow on a canvas with agents, tools and rules, run it with gates where you decide, and replay every run.',
  ),
  '/product/packs': page(
    '/product/packs',
    'Official packs',
    'Five ready-made workflows: impulse coaching, job applications, a content studio, a forecasting desk and a market research desk.',
  ),
  '/product/marketplace': page(
    '/product/marketplace',
    'Marketplace',
    'Publish a workflow as a versioned pack, publicly or privately with invites, and decide which apps may run it.',
  ),
  '/product/developers': page(
    '/product/developers',
    'Developers',
    'Register a developer app, get OAuth client credentials and run workflows from your own software through the consumer API.',
  ),
  '/product/build': page(
    '/product/build',
    'Tevrin Build',
    'Tevrin Build runs the software development lifecycle, from idea to release, with gates, versioned artefacts, rollback and your Git host.',
  ),
  '/how-it-works': page(
    '/how-it-works',
    'How it works',
    'Two walk-throughs: build and run a workflow in Tevrin Engine, and take an idea to a release in Tevrin Build.',
  ),
  '/integrations': page(
    '/integrations',
    'Integrations',
    'The LLM providers, Git hosts, issue trackers, deployment platforms, databases, market data, notification channels and APIs Tevrin works with.',
  ),
  '/security': page(
    '/security',
    'Security',
    'How Tevrin handles sign-in, secrets, app access, isolation, HTTP tools, artefacts, audit events and browser security.',
  ),
  '/faq': page('/faq', 'FAQ', 'Answers to common questions about Tevrin: Engine and Build, gates, apps, models, keys, pricing and more.'),
  '/changelog': page('/changelog', 'Changelog', 'What changed in each Tevrin version, newest first.'),
  '/pricing': page(
    '/pricing',
    'Pricing',
    'Tevrin is free while in preview. What is included, what you bring, and the limits that apply today.',
  ),
  '/demo': page('/demo', 'Sample run', 'A sample Tevrin run with example data. No account needed.'),
}
