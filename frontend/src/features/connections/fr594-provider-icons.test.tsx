import { render, screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { brandIcons, ProviderIcon, type BrandIconSlug } from '../../components/brand-icons'
import { signInAs } from '../../mocks/handlers/auth'
import { bitbucketDb } from '../../mocks/handlers/bitbucket'
import { seedCredential } from '../../mocks/handlers/connections'
import { renderRoute } from '../../test/render'
import { DeploymentProviderLogo, deploymentProviderIcons } from '../deployments/deployment-provider-logo'
import { PlatformLogo } from './platform-logos'

/** The `d` of the decorative mark inside an element (the first `svg[aria-hidden] path`). */
function markPath(element: Element): string | null | undefined {
  return element.querySelector('svg[aria-hidden="true"] path')?.getAttribute('d')
}

describe('FR-594 one set of provider icons', () => {
  const platforms = ['vercel', 'netlify', 'cloudflare', 'render', 'railway', 'supabase', 'jira', 'linear', 'github', 'gitlab', 'bitbucket'] as const

  it.each(platforms.map((p) => [p]))('FR594_platform_mark: %s draws its Simple Icons mark in currentColor', (provider) => {
    const { container } = render(<PlatformLogo provider={provider} />)

    const svg = container.querySelector('svg')
    expect(svg).toHaveAttribute('aria-hidden', 'true')
    expect(svg).toHaveAttribute('fill', 'currentColor')
    expect(svg).toHaveAttribute('viewBox', '0 0 24 24')
    // Exactly one path, the shared data: no drawn lookalike and no fixed brand colour, so it works in both themes.
    expect(container.querySelectorAll('path')).toHaveLength(1)
    expect(markPath(container)).toBe(brandIcons[provider as BrandIconSlug])
    expect(container.querySelector('[fill]:not(svg)')).toBeNull()
  })

  it('FR594_neutral_icons: OpenAI, Slack and Teams, which Simple Icons doesn’t carry, get a neutral icon', () => {
    for (const generic of ['openai', 'slack', 'teams'] as const) {
      const { container, unmount } = render(<ProviderIcon icon={{ generic }} />)
      const svg = container.querySelector('svg')
      expect(svg, generic).toHaveAttribute('aria-hidden', 'true')
      expect(svg?.getAttribute('class'), generic).toContain('lucide')
      unmount()
    }
  })

  it('FR594_connections_marks: Source control names GitHub, GitLab and Bitbucket with their marks, and LLM keys show the provider’s', async () => {
    const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    seedCredential({ userId: me.id, label: 'Work key', apiKey: 'sk-ant-xxxxa1b2' })
    await renderRoute('/settings/connections')
    await screen.findByRole('heading', { level: 1, name: 'Connections' })

    const source = screen.getByRole('region', { name: 'Source control' })
    for (const [name, slug] of [
      ['GitHub', 'github'],
      ['GitLab', 'gitlab'],
      ['Bitbucket', 'bitbucket'],
    ] as const) {
      const heading = await within(source).findByRole('heading', { level: 3, name })
      expect(markPath(heading), name).toBe(brandIcons[slug])
    }

    const llm = screen.getByRole('region', { name: 'LLM providers' })
    const key = await within(llm).findByRole('listitem', { name: 'Anthropic key Work key' })
    expect(markPath(key)).toBe(brandIcons.anthropic)
    const keyless = within(llm).getByRole('list', { name: 'Providers without a key' })
    const ollama = within(keyless).getByText('Ollama').closest('li')
    expect(ollama && markPath(ollama)).toBe(brandIcons.ollama)

    for (const name of ['Vercel', 'Netlify', 'Cloudflare', 'Render', 'Railway', 'Supabase']) {
      const [region] = screen.getAllByRole('region', { name })
      if (region === undefined) {
        throw new Error(`no ${name} region`)
      }
      const heading = within(region).getByRole('heading', { level: 3, name })
      expect(markPath(heading), name).toBe(brandIcons[name.toLowerCase() as BrandIconSlug])
    }
  })

  it.each(Object.keys(deploymentProviderIcons).map((p) => [p]))(
    'FR594_deployment_mark: the %s deployment provider draws its mark from the shared set (no drawn GitHub Pages mark)',
    (provider) => {
      const p = provider as keyof typeof deploymentProviderIcons
      const { container } = render(<DeploymentProviderLogo provider={p} />)
      const svg = container.querySelector('svg')
      expect(svg).toHaveAttribute('aria-hidden', 'true')
      expect(container.querySelector('rect')).toBeNull()
      const spec = deploymentProviderIcons[p]
      if ('brand' in spec) {
        expect(svg).toHaveAttribute('fill', 'currentColor')
        expect(markPath(container)).toBe(brandIcons[spec.brand])
      } else {
        expect(svg?.getAttribute('class')).toContain('lucide')
      }
    },
  )

  it('FR594_github_pages: GitHub Pages uses its Simple Icons mark', () => {
    const { container } = render(<DeploymentProviderLogo provider="github_pages" />)
    expect(markPath(container)).toBe(brandIcons.githubpages)
  })

  it('FR594_admin_git_hosts: Admin → Integrations heads GitLab and Bitbucket with the shared monochrome marks', async () => {
    signInAs({ email: 'admin@example.com', name: 'Ada Admin', systemRole: 'admin' })
    await renderRoute('/admin/integrations')

    for (const [name, slug] of [
      ['GitLab', 'gitlab'],
      ['Bitbucket', 'bitbucket'],
    ] as const) {
      const panel = await screen.findByRole('region', { name })
      const heading = within(panel).getByRole('heading', { level: 3, name })
      expect(markPath(heading), name).toBe(brandIcons[slug])
      // No fixed brand colours: every mark is currentColor, so it works in both themes.
      expect(panel.querySelector('svg [fill^="#"]'), name).toBeNull()
    }
  })

  it('FR594_link_panel: the Git-host link confirmation shows the shared Bitbucket mark', async () => {
    signInAs({ email: 'ada@example.com' })
    bitbucketDb.pendingLink = { login: 'ada-bb', email: 'ada@example.com', expiresAt: '2099-01-01T00:00:00Z' }
    await renderRoute('/login?link=bitbucket')

    const panel = await screen.findByRole('region', { name: 'Link your Bitbucket account' })
    expect(markPath(panel)).toBe(brandIcons.bitbucket)
    expect(panel.querySelector('svg [fill^="#"]')).toBeNull()
  })
})
