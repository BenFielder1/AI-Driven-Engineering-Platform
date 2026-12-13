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

/** FR-546: the header, left to right after the logo. The mobile sheet lists the same links. */
export const headerLinks: readonly NavLink[] = [
  { label: 'Engine', href: '/product/engine' },
  { label: 'Build', href: '/product/build' },
  { label: 'Marketplace', href: '/product/marketplace' },
  { label: 'Developers', href: '/product/developers' },
  { label: 'Pricing', href: '/pricing' },
  docsLink,
]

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
