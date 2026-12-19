import type { ProviderIconSpec } from '../../../components/brand-icons'
import { docsUrl } from './site-nav'

/**
 * FR-212, FR-215, FR-222, FR-547: what Tevrin works with. Every name here is implemented in the backend (the provider enums
 * and adapters listed in pages/integrations-page.test.tsx); nothing planned or unimplemented is listed. Sources:
 * docs/guides/*.md, docs/operations/market-data.md, the 0.1.0–0.9.0 specs and SPEC 1.0.0 §3.4–§3.6. FR-547: market data
 * and the consumer API are listed; Docker and Kubernetes are not presented as install targets (FR-545). FR-596: the local
 * development LLM server isn't listed on the marketing site.
 */

/** FR-594: a mark from the shared icon set; brands Simple Icons doesn't carry get a neutral icon, never a lookalike. */
export type IntegrationIcon = ProviderIconSpec

export interface Integration {
  name: string
  icon: IntegrationIcon
  /** One line: what Tevrin does with it. */
  does: string
}

export interface IntegrationGroup {
  id:
    | 'llm-providers'
    | 'git-hosts'
    | 'issue-trackers'
    | 'deployment-platforms'
    | 'databases'
    | 'market-data'
    | 'notifications'
    | 'consumer-api'
  title: string
  summary: string
  docsHref: string
  items: readonly Integration[]
}

export const integrationGroups: readonly IntegrationGroup[] = [
  {
    id: 'llm-providers',
    title: 'LLM providers',
    summary: 'Every agent runs behind one provider abstraction. Choose the provider and model per project or app, with your own key.',
    docsHref: docsUrl('guides/llm-providers/'),
    items: [
      { name: 'Anthropic', icon: { brand: 'anthropic' }, does: 'Claude models for every agent, with streaming and continued long answers.' },
      { name: 'OpenAI', icon: { generic: 'openai' }, does: 'GPT models for every agent on the Responses API, with your own key or an allowed system key.' },
      { name: 'Google Gemini', icon: { brand: 'gemini' }, does: 'Gemini models with a Google AI Studio key, sent in a header and never in the address.' },
      { name: 'xAI Grok', icon: { generic: 'xai' }, does: 'Grok models with your own xAI key.' },
      { name: 'Mistral', icon: { brand: 'mistral' }, does: 'Mistral models with your own key from La Plateforme.' },
      { name: 'OpenRouter', icon: { brand: 'openrouter' }, does: 'Hundreds of models from many labs through one key; search them when you pick a model.' },
      { name: 'Fake provider', icon: { generic: 'fake' }, does: 'Returns deterministic sample answers, for tests and local development.' },
    ],
  },
  {
    id: 'git-hosts',
    title: 'Git hosts',
    summary: 'Sign in with your Git host, pick or import a repository, and let Tevrin open, check and merge the pull request.',
    docsHref: docsUrl('guides/connections/'),
    items: [
      {
        name: 'GitHub',
        icon: { brand: 'github' },
        does: 'Sign-in, repo picker and creation, pull requests, check runs, merge, tags and GitHub Releases through the Tevrin GitHub App.',
      },
      {
        name: 'GitLab',
        icon: { brand: 'gitlab' },
        does: 'gitlab.com and allow-listed self-managed instances: sign-in, merge requests, CI status, releases and import.',
      },
      {
        name: 'Bitbucket',
        icon: { brand: 'bitbucket' },
        does: 'Bitbucket Cloud: sign-in, repo picker, pull requests, build status, merge and import.',
      },
      {
        name: 'Local Git',
        icon: { brand: 'git' },
        does: 'A Git repository on the Tevrin server, for trying the lifecycle without a Git host.',
      },
    ],
  },
  {
    id: 'issue-trackers',
    title: 'Issue trackers',
    summary: 'Import work items as a read-only snapshot that the agents read with your idea. Tevrin only reads from trackers.',
    docsHref: docsUrl('guides/issue-trackers/'),
    items: [
      { name: 'Jira', icon: { brand: 'jira' }, does: 'Imports Jira Cloud issues by key or JQL query, with a scoped read-only token.' },
      { name: 'Linear', icon: { brand: 'linear' }, does: 'Imports Linear issues with a read-only API key.' },
      { name: 'GitHub Issues', icon: { brand: 'github' }, does: 'Imports issues through your GitHub connection and the GitHub App.' },
      { name: 'GitLab Issues', icon: { brand: 'gitlab' }, does: 'Imports issues through your GitLab connection.' },
    ],
  },
  {
    id: 'deployment-platforms',
    title: 'Deployment platforms',
    summary: 'Preview deployments during review and production deployments on release, built from your Git host.',
    docsHref: docsUrl('guides/deployments-and-databases/'),
    items: [
      { name: 'Vercel', icon: { brand: 'vercel' }, does: 'Frontend previews in review and production on release, with promote and redeploy.' },
      { name: 'Netlify', icon: { brand: 'netlify' }, does: 'Frontend preview and production deployments.' },
      { name: 'Cloudflare', icon: { brand: 'cloudflare' }, does: 'Workers Builds and Pages deployments for preview and production.' },
      { name: 'GitHub Pages', icon: { brand: 'githubpages' }, does: 'Static frontends, deployed through the Tevrin GitHub App.' },
      { name: 'Render', icon: { brand: 'render' }, does: 'Static sites and web services, with separate preview services.' },
      { name: 'Railway', icon: { brand: 'railway' }, does: 'Frontend, backend and database in one shared Railway project (repositories on GitHub).' },
    ],
  },
  {
    id: 'databases',
    title: 'Databases',
    summary: 'Provision or link a database per environment, wire it into env vars, and migrate it safely.',
    docsHref: docsUrl('guides/deployments-and-databases/'),
    items: [
      { name: 'Supabase', icon: { brand: 'supabase' }, does: 'Creates or links a project (BaaS or host mode) and applies the version’s migrations on release.' },
      { name: 'Render Postgres', icon: { brand: 'render' }, does: 'Creates or links a Postgres database per environment and wires its URL in.' },
      { name: 'Railway Postgres', icon: { brand: 'railway' }, does: 'Creates or links a Postgres database per environment and wires its URL in.' },
      { name: 'PostgreSQL', icon: { brand: 'postgresql' }, does: 'Tevrin keeps its own state in PostgreSQL 18.' },
    ],
  },
  {
    id: 'market-data',
    title: 'Market data',
    summary: 'The forecasting and market research desks read public market data through read-only adapters. Nothing is bet or traded.',
    docsHref: docsUrl('operations/market-data/'),
    items: [
      { name: 'Polymarket', icon: { generic: 'market' }, does: 'Reads a public prediction market and its price for the forecasting desk, and how it resolved.' },
      { name: 'Alpaca', icon: { generic: 'market' }, does: 'Reads daily US stock and ETF prices for the market research desk. Only market data, never trading.' },
    ],
  },
  {
    id: 'notifications',
    title: 'Notification channels',
    summary: 'Gates waiting, releases, failures and connection problems reach the right people, with signed one-click approval links.',
    docsHref: docsUrl('guides/notifications/'),
    items: [
      { name: 'In-app', icon: { generic: 'in-app' }, does: 'A notification list in Tevrin, updated live.' },
      { name: 'Email', icon: { generic: 'email' }, does: 'Email over your SMTP server, including one-click approval links.' },
      { name: 'Slack', icon: { generic: 'slack' }, does: 'Project messages to a Slack incoming webhook.' },
      { name: 'Microsoft Teams', icon: { generic: 'teams' }, does: 'Project messages to a Teams incoming webhook.' },
      { name: 'Webhook', icon: { generic: 'webhook' }, does: 'Signed (HMAC-SHA256) JSON deliveries to your own endpoint.' },
    ],
  },
  {
    id: 'consumer-api',
    title: 'Your own apps',
    summary: 'Developer apps run published workflows from your own software, with OAuth client credentials and a scope per workflow.',
    docsHref: docsUrl('guides/integrate-a-workflow/'),
    items: [
      { name: 'Consumer API', icon: { generic: 'api' }, does: 'A versioned REST API (/v1) to list workflows, start runs, read artefacts and decide gates.' },
      { name: 'OAuth 2.0', icon: { generic: 'oauth' }, does: 'Client credentials from Tevrin’s own authorization server, with dynamic client registration.' },
      { name: 'App webhooks', icon: { generic: 'webhook' }, does: 'Signed deliveries when a run finishes or a gate waits, retried with back-off.' },
    ],
  },
]

/** FR-212: the "Works with" strip on Home, in the spec's order. Not customers. */
export const worksWith: readonly { name: string; icon: IntegrationIcon }[] = [
  { name: 'GitHub', icon: { brand: 'github' } },
  { name: 'GitLab', icon: { brand: 'gitlab' } },
  { name: 'Bitbucket', icon: { brand: 'bitbucket' } },
  { name: 'Jira', icon: { brand: 'jira' } },
  { name: 'Linear', icon: { brand: 'linear' } },
  { name: 'Railway', icon: { brand: 'railway' } },
  { name: 'Render', icon: { brand: 'render' } },
  { name: 'Vercel', icon: { brand: 'vercel' } },
  { name: 'Netlify', icon: { brand: 'netlify' } },
  { name: 'Cloudflare', icon: { brand: 'cloudflare' } },
  { name: 'Supabase', icon: { brand: 'supabase' } },
  { name: 'Anthropic', icon: { brand: 'anthropic' } },
  { name: 'OpenAI', icon: { generic: 'openai' } },
  { name: 'Google Gemini', icon: { brand: 'gemini' } },
  { name: 'xAI Grok', icon: { generic: 'xai' } },
  { name: 'Mistral', icon: { brand: 'mistral' } },
  { name: 'OpenRouter', icon: { brand: 'openrouter' } },
]
