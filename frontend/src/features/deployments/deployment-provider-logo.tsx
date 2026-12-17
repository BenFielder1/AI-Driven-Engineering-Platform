import { ProviderIcon, type ProviderIconSpec } from '../../components/brand-icons'
import type { Schemas } from '../../api/client'

/**
 * FR-594: each deployment provider's mark from the shared icon set (official Simple Icons marks in `currentColor`);
 * the Fake provider isn't a brand, so it gets a neutral icon.
 */
export const deploymentProviderIcons = {
  vercel: { brand: 'vercel' },
  netlify: { brand: 'netlify' },
  cloudflare: { brand: 'cloudflare' },
  render: { brand: 'render' },
  railway: { brand: 'railway' },
  github_pages: { brand: 'githubpages' },
  fake: { generic: 'fake' },
} as const satisfies Record<Schemas['DeploymentProvider'], ProviderIconSpec>

/**
 * A deployment provider's mark (SPEC §7: inline SVG, no external images). Decorative: the provider's name is always
 * written next to it.
 */
export function DeploymentProviderLogo({ provider, className }: { provider: Schemas['DeploymentProvider']; className?: string }) {
  return <ProviderIcon icon={deploymentProviderIcons[provider]} className={className} />
}
