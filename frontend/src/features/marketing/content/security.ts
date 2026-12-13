import { docsUrl, type NavLink } from './site-nav'

/**
 * FR-217, FR-222, FR-547: factual security statements only, each with the docs page that backs it. Sources: docs/guides
 * (connections, github-app, notifications, build-a-pack, publish-and-share, integrate-a-workflow), docs/reference
 * (architecture, oauth, testing), 0.1.0 §4.3/§4.6, 0.2.0 FR-71, 0.3.0 security headers, and SPEC 1.0.0 §2, §3.4–§3.6,
 * §3.9, §3.11, §4.107 and §8 (sign-in through Tevrin's identity provider, client credentials, scopes, isolation, HTTP
 * tool rules, consumer secrets).
 */
export interface SecurityFact {
  id: string
  title: string
  body: string
  icon: 'key' | 'user' | 'clock' | 'eye' | 'lock' | 'list' | 'shield' | 'globe' | 'flask' | 'login' | 'app' | 'scope' | 'wall' | 'network' | 'vault'
  link: NavLink
}

export const securityFacts: readonly SecurityFact[] = [
  {
    id: 'sign-in',
    title: 'Sign-in through Tevrin’s own identity provider',
    body: 'Passwords and Git-host sign-in happen only on Tevrin’s identity provider, never on the web app’s domain. The web app signs in with the OpenID Connect code flow and PKCE.',
    icon: 'login',
    link: { label: 'OAuth reference', href: docsUrl('reference/oauth/'), external: true },
  },
  {
    id: 'client-credentials',
    title: 'Client credentials for apps',
    body: 'Developer apps get OAuth client credentials. The secret is shown once and stored only as a hash, and access tokens last 30 minutes.',
    icon: 'app',
    link: { label: 'Integrate a workflow', href: docsUrl('guides/integrate-a-workflow/'), external: true },
  },
  {
    id: 'scopes',
    title: 'A scope per workflow',
    body: 'Each workflow has its own scope. Every consumer API call checks the token’s scope and the app’s grant, so removed access stops at once. Anything an app may not see answers 404.',
    icon: 'scope',
    link: { label: 'OAuth reference', href: docsUrl('reference/oauth/'), external: true },
  },
  {
    id: 'isolation',
    title: 'Consumers and publishers are kept apart',
    body: 'A publisher never reads an app’s runs, inputs or artefacts. An app never reads a pack’s prompts, tool details or secrets, or another app’s runs. Each rule has a test that tries the forbidden read.',
    icon: 'wall',
    link: { label: 'Architecture', href: docsUrl('reference/architecture/'), external: true },
  },
  {
    id: 'http-tools',
    title: 'HTTP tools are fenced in',
    body: 'Agents’ HTTP tools reach public HTTPS addresses only, follow no redirects, and have time and size caps. A destructive tool always waits for a person’s approval.',
    icon: 'network',
    link: { label: 'Build a pack', href: docsUrl('guides/build-a-pack/'), external: true },
  },
  {
    id: 'consumer-secrets',
    title: 'Consumer secrets stay with the consumer',
    body: 'An app’s own secret values are encrypted at rest, never shown, sent only to confirmed hosts over HTTPS, and never readable by the publisher.',
    icon: 'vault',
    link: { label: 'Publish and share', href: docsUrl('guides/publish-and-share/'), external: true },
  },
  {
    id: 'secrets',
    title: 'Secrets are encrypted and never shown again',
    body: 'Git, LLM, tracker and platform tokens, webhook URLs and the GitHub App’s keys are checked when added, encrypted at rest with ASP.NET Core Data Protection, and never returned by the API.',
    icon: 'key',
    link: { label: 'Connections guide', href: docsUrl('guides/connections/'), external: true },
  },
  {
    id: 'personal-connections',
    title: 'Connections are personal',
    body: 'Each person adds their own connections. A project Owner can bind only their own connection to a project; nobody can use someone else’s.',
    icon: 'user',
    link: { label: 'Connections guide', href: docsUrl('guides/connections/'), external: true },
  },
  {
    id: 'github-tokens',
    title: 'Short-lived GitHub App tokens',
    body: 'Background Git work uses GitHub App installation tokens minted per job, scoped to the repository and cached for at most 55 minutes. They never touch disk, remote URLs or logs.',
    icon: 'clock',
    link: { label: 'GitHub App guide', href: docsUrl('guides/github-app/'), external: true },
  },
  {
    id: 'repo-tools',
    title: 'Read-only repository tools, with secret redaction',
    body: 'Agents read code through list, read and search tools on a credential-free snapshot. They can’t run commands. Lines that look like secrets are redacted before they reach a model, and generated code is scanned for secrets before it is committed.',
    icon: 'eye',
    link: { label: '0.2.0 notes (repository tools)', href: docsUrl('history/0.2.0/'), external: true },
  },
  {
    id: 'artifacts',
    title: 'Locked artifacts are immutable and hashed',
    body: 'Approving an artifact locks it with a SHA-256 content hash. New content is a new version; rollback and invalidation never rewrite history, and a hash mismatch raises an integrity alert.',
    icon: 'lock',
    link: { label: 'Architecture', href: docsUrl('reference/architecture/'), external: true },
  },
  {
    id: 'audit',
    title: 'Every change is an audit event',
    body: 'Transitions, gate decisions, artifact changes, agent runs and releases are recorded as append-only events, with a per-project activity feed and an admin event log.',
    icon: 'list',
    link: { label: 'Architecture', href: docsUrl('reference/architecture/'), external: true },
  },
  {
    id: 'headers',
    title: 'Content Security Policy and security headers',
    body: 'Every page gets a nonce-based Content Security Policy, frame-ancestors none, X-Content-Type-Options nosniff and a strict referrer policy. Approval links are signed and single-use, and webhooks are HMAC-signed.',
    icon: 'shield',
    link: { label: 'Architecture', href: docsUrl('reference/architecture/'), external: true },
  },
  {
    id: 'no-third-party',
    title: 'No third-party scripts',
    body: 'This site and the app load no third-party scripts, fonts, images or analytics. Fonts are served by Tevrin itself.',
    icon: 'globe',
    link: { label: 'Configuration', href: docsUrl('reference/configuration/'), external: true },
  },
  {
    id: 'tests',
    title: 'Agents are faked in tests',
    body: 'Every agent call sits behind one provider abstraction. Tests use a deterministic Fake provider and stub HTTP, so no test sends your data to a real model or platform.',
    icon: 'flask',
    link: { label: 'Testing', href: docsUrl('reference/testing/'), external: true },
  },
]
