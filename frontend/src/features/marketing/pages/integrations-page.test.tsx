import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { renderRoute } from '../../../test/render'
import { brandIcons } from '../../../components/brand-icons'
import { integrationGroups, worksWith } from '../content/integrations'

afterEach(() => {
  setTheme('light')
})

/**
 * FR-215 / FR-222: every integration the site names is implemented. Derived by hand from the backend enums (update
 * this list when they change, never to admit something unimplemented):
 * - Git hosts: `GitProvider` (GithubPat, GithubApp, Gitlab, Bitbucket, Local) in Tevrin.Domain/Entities/EntityEnums.cs
 * - Issue trackers: `TrackerProvider` (Jira, Linear, Github, Gitlab) in Tevrin.Domain/Trackers/SourceItem.cs
 * - LLM providers: `LlmProvider` (Anthropic, Openai, Gemini, Xai, Mistral, Openrouter, Ollama, Fake) in
 *   Tevrin.Engine.Domain/Entities/EntityEnums.cs (FR-598). D-1.0.0-98: the Fake provider is
 *   listed for tests and development, never as a way to try Tevrin (the hosted service turns it off, FR-157). FR-596: the
 *   local development server is supported but not listed on the marketing site
 * - Deployment platforms: `DeploymentProvider` (Vercel, Netlify, Cloudflare, Render, Railway, GithubPages; not Fake) in
 *   Tevrin.Domain/Entities/Deployment.cs
 * - Databases: `ManagedDatabaseProvider` (Supabase, Render, Railway; External and Fake not listed) in
 *   Tevrin.Domain/Entities/ManagedDatabase.cs, plus PostgreSQL, Tevrin's own database (D-V5-1)
 * - Notification channels: `NotificationChannelType` (Email, Slack, Teams, Webhook) in EntityEnums.cs, plus in-app (FR-47)
 * - Market data (FR-547): the read-only adapters in Tevrin.Infrastructure/MarketData/Polymarket and /Alpaca (0.9.0)
 * - Your own apps (FR-547): the consumer API host (Tevrin.ConsumerApi, FR-489), the auth host's client credentials and
 *   RFC 7591 registration (Tevrin.Auth, FR-468, FR-474) and app webhooks (FR-498)
 */
const BACKEND_SUPPORTED: Record<string, readonly string[]> = {
  'llm-providers': ['Anthropic', 'OpenAI', 'Google Gemini', 'xAI Grok', 'Mistral', 'OpenRouter', 'Ollama', 'Fake provider'],
  'git-hosts': ['GitHub', 'GitLab', 'Bitbucket', 'Local Git'],
  'issue-trackers': ['Jira', 'Linear', 'GitHub Issues', 'GitLab Issues'],
  'deployment-platforms': ['Vercel', 'Netlify', 'Cloudflare', 'GitHub Pages', 'Render', 'Railway'],
  databases: ['Supabase', 'Render Postgres', 'Railway Postgres', 'PostgreSQL'],
  'market-data': ['Polymarket', 'Alpaca'],
  notifications: ['In-app', 'Email', 'Slack', 'Microsoft Teams', 'Webhook'],
  'consumer-api': ['Consumer API', 'OAuth 2.0', 'App webhooks'],
}

const ALL_SUPPORTED = new Set(Object.values(BACKEND_SUPPORTED).flat())

describe('FR-215 Integrations', () => {
  it('FR215_names_supported: every listed name is in the backend-supported list for its group', () => {
    for (const group of integrationGroups) {
      const supported = BACKEND_SUPPORTED[group.id] ?? []
      for (const item of group.items) {
        expect(supported, `${group.id}: ${item.name}`).toContain(item.name)
      }
    }
  })

  it('FR212_FR215_works_with_supported: every "Works with" name on Home is supported', () => {
    for (const item of worksWith) {
      expect(ALL_SUPPORTED.has(item.name), item.name).toBe(true)
    }
  })

  it('FR222_brand_marks: brand marks are Simple Icons path data; every icon resolves', () => {
    for (const item of [...integrationGroups.flatMap((g) => g.items), ...worksWith]) {
      if ('brand' in item.icon) {
        expect(brandIcons[item.icon.brand], item.name).toMatch(/^[MmZzLlHhVvCcSsQqTtAa0-9.,\s-]+$/)
      }
    }
  })

  it('FR594_shared_marks: GitHub, Bitbucket and the six deployment and database platforms use their Simple Icons marks', async () => {
    await renderRoute('/integrations')
    await screen.findByRole('heading', { level: 1 })

    const marked = {
      GitHub: brandIcons.github,
      Bitbucket: brandIcons.bitbucket,
      'GitHub Issues': brandIcons.github,
      Vercel: brandIcons.vercel,
      Netlify: brandIcons.netlify,
      Cloudflare: brandIcons.cloudflare,
      Render: brandIcons.render,
      Railway: brandIcons.railway,
      Supabase: brandIcons.supabase,
      Anthropic: brandIcons.anthropic,
      'Google Gemini': brandIcons.gemini,
      Mistral: brandIcons.mistral,
      OpenRouter: brandIcons.openrouter,
    }
    const cards = screen.getAllByTestId('integration-card')
    for (const [name, path] of Object.entries(marked)) {
      const card = cards.find((c) => within(c).getByRole('heading', { level: 3 }).textContent === name)
      expect(card?.querySelector('svg[aria-hidden="true"] path')?.getAttribute('d'), name).toBe(path)
    }
  })

  it('FR547_groups: every group is listed, including market data and your own apps, and nothing names Docker or Kubernetes', () => {
    expect(integrationGroups.map((g) => g.id)).toEqual(Object.keys(BACKEND_SUPPORTED))
    const text = integrationGroups.flatMap((g) => [g.title, g.summary, ...g.items.map((i) => i.does)]).join(' ')
    expect(text).not.toMatch(/docker|kubernetes/i)
  })

  it('FR215_page: grouped cards with a one-line description each, and a docs link per group', async () => {
    await renderRoute('/integrations')
    await screen.findByRole('heading', { level: 1, name: 'Works with the tools you already use' })

    // FR-215, FR-555: the h2s are two-tone headings.
    expect(within(screen.getByRole('main')).getAllByRole('heading', { level: 2 }).every((h) => h.dataset.slot === 'heading')).toBe(true)
    expect(screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual(
      expect.arrayContaining([
        'LLM providers',
        'Git hosts',
        'Issue trackers',
        'Deployment platforms',
        'Databases',
        'Market data',
        'Notification channels',
        'Your own apps',
      ]),
    )
    const cards = screen.getAllByTestId('integration-card')
    expect(cards).toHaveLength(integrationGroups.reduce((n, g) => n + g.items.length, 0))
    for (const card of cards) {
      expect(within(card).getByRole('heading', { level: 3 }).textContent).not.toBe('')
      expect(card.querySelectorAll('p')).toHaveLength(1)
    }
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
  })

  it.each(THEMES.map((t) => [t]))('FR215_axe: /integrations has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderRoute('/integrations')
    await screen.findByRole('heading', { level: 1 })

    expect(await axeViolations(container)).toEqual([])
  })
})
