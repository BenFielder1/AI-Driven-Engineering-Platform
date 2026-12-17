import { ProviderIcon, type BrandIconSlug } from '../../components/brand-icons'
import type { PlatformProvider } from './platform-connections-api'

/** FR-594: each provider's Simple Icons mark, from the icon set the app shares with the marketing site. */
const marks: Readonly<Record<PlatformProvider | 'github' | 'gitlab' | 'bitbucket', BrandIconSlug>> = {
  jira: 'jira',
  linear: 'linear',
  github: 'github',
  gitlab: 'gitlab',
  bitbucket: 'bitbucket',
  vercel: 'vercel',
  netlify: 'netlify',
  cloudflare: 'cloudflare',
  render: 'render',
  railway: 'railway',
  supabase: 'supabase',
}

/**
 * Marks for the Git hosts, deployment platforms, databases and issue trackers (FR-142, FR-165, FR-594; SPEC §7: inline
 * SVG, no external images, the CSP stays `img-src 'self' data:`). Official marks in `currentColor`, so they keep their
 * contrast in both themes. Decorative: the provider's name is always written next to the mark.
 */
export function PlatformLogo({ provider, className }: { provider: PlatformProvider | 'github' | 'gitlab' | 'bitbucket'; className?: string }) {
  return <ProviderIcon icon={{ brand: marks[provider] }} className={className} />
}
