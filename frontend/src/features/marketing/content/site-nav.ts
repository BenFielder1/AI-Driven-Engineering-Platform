import { DOCS_URL } from '../../../lib/site'

/**
 * FR-210, FR-222, FR-546: the marketing header and footer links. Internal links are app paths (client navigation),
 * with an optional `hash` for a section; external ones (the docs site) open in a new tab and are marked with ↗ and a
 * "(opens in a new tab)" label. FR-545: no link to the repository and no self-hosting pages.
 */

/** A page on the docs site (FR-224), e.g. `docsUrl('reference/api-and-contract/')`. */
export function docsUrl(path = ''): string {
  return `${DOCS_URL}${path}`
}

/**
 * FR-548: the official pack guides' docs URLs (`docs/packs/<slug>/` from M113). Keyed by the pack's id in Tevrin.
 */
export const packDocsSlugs = {
  coach: 'impulse-coaching',
  careers: 'job-applications',
  studio: 'content-studio',
  forecasting: 'forecasting-desk',
  markets: 'market-research-desk',
} as const

export type OfficialPackId = keyof typeof packDocsSlugs

export function packDocsUrl(pack: OfficialPackId): string {
  return docsUrl(`packs/${packDocsSlugs[pack]}/`)
}

export interface NavLink {
  label: string
  href: string
  /** A section on the page (`/product/engine#builder`); internal links only. */
  hash?: string
  /** Off-site (docs): new tab. */
  external?: boolean
}

export const docsLink: NavLink = { label: 'Docs', href: docsUrl(), external: true }

/** FR-585: a link in a header panel, with its one-line description. */
export interface NavItem extends NavLink {
  description: string
}

/** FR-585: a header group, opened as a disclosure panel (desktop) or an accordion (the sheet below `lg`). */
export interface NavGroup {
  id: 'product' | 'developers' | 'resources'
  label: string
  items: readonly NavItem[]
}

/**
 * FR-585: the header's groups, left to right after the logo, then Pricing as a plain link. The mobile sheet shows the
 * same groups. Every internal link is a marketing route (src/lib/app-paths.ts); Developers has one page, so its panel
 * adds the docs' developer guides.
 */
export const headerGroups: readonly NavGroup[] = [
  {
    id: 'product',
    label: 'Product',
    items: [
      { label: 'Engine', href: '/product/engine', description: 'Design AI workflows on a canvas and run them with your gates.' },
      { label: 'Build', href: '/product/build', description: 'Take an idea to a released version, through your Git host.' },
      { label: 'Packs', href: '/product/packs', description: 'The official workflows Tevrin ships, ready to run.' },
      { label: 'Marketplace', href: '/product/marketplace', description: 'Publish, share and install versioned workflow packs.' },
    ],
  },
  {
    id: 'developers',
    label: 'Developers',
    items: [
      { label: 'Developer apps', href: '/product/developers', description: 'Run published workflows from your own software.' },
      {
        label: 'Integrate a workflow',
        href: docsUrl('guides/integrate-a-workflow/'),
        external: true,
        description: 'The guide: register an app, start a run, decide a gate.',
      },
      {
        label: 'Consumer API reference',
        href: docsUrl('reference/consumer-api/'),
        external: true,
        description: 'The versioned /v1 endpoints for runs, artefacts and gates.',
      },
      {
        label: 'OAuth reference',
        href: docsUrl('reference/oauth/'),
        external: true,
        description: 'Client credentials, scopes and dynamic client registration.',
      },
    ],
  },
  {
    id: 'resources',
    label: 'Resources',
    items: [
      { label: 'How it works', href: '/how-it-works', description: 'Step-by-step walk-throughs of Engine and Build.' },
      { label: 'Integrations', href: '/integrations', description: 'The models, Git hosts, platforms and channels it works with.' },
      { label: 'Security', href: '/security', description: 'How sign-in, secrets, app access and audit work.' },
      { label: 'FAQ', href: '/faq', description: 'Answers to common questions, including pricing.' },
      { label: 'Changelog', href: '/changelog', description: 'What changed in each version, newest first.' },
      { ...docsLink, description: 'Guides and references for every feature.' },
    ],
  },
]

/** FR-585: Pricing sits after the groups as a plain link. */
export const pricingLink: NavLink = { label: 'Pricing', href: '/pricing' }

export interface FooterColumn {
  title: string
  links: readonly NavLink[]
}

/** FR-546: the footer's four columns. */
export const footerColumns: readonly FooterColumn[] = [
  {
    title: 'Tevrin Engine',
    links: [
      { label: 'Overview', href: '/product/engine' },
      { label: 'Workflow builder', href: '/product/engine', hash: 'builder' },
      { label: 'Rules', href: '/product/engine', hash: 'rules' },
      { label: 'Runs', href: '/product/engine', hash: 'runs' },
      { label: 'Official packs', href: '/product/packs' },
      { label: 'Sample run', href: '/demo' },
    ],
  },
  {
    title: 'Share and integrate',
    links: [
      { label: 'Marketplace', href: '/product/marketplace' },
      { label: 'Developer apps', href: '/product/developers' },
      { label: 'Consumer API reference', href: docsUrl('reference/consumer-api/'), external: true },
      { label: 'OAuth reference', href: docsUrl('reference/oauth/'), external: true },
    ],
  },
  {
    title: 'Tevrin Build',
    links: [
      { label: 'Overview', href: '/product/build' },
      { label: 'How it works', href: '/how-it-works', hash: 'build' },
      { label: 'Integrations', href: '/integrations' },
    ],
  },
  {
    title: 'Resources',
    links: [
      docsLink,
      { label: 'How it works', href: '/how-it-works' },
      { label: 'Changelog', href: '/changelog' },
      { label: 'Pricing', href: '/pricing' },
      { label: 'Security', href: '/security' },
      { label: 'FAQ', href: '/faq' },
    ],
  },
]
