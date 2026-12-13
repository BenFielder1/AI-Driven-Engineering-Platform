import { docs, type ProductPageContent } from './product'

/**
 * FR-543, §7.1 coverage (Marketplace and Developers rows): `/product/marketplace` and `/product/developers`. Sources:
 * SPEC 1.0.0 §3.4 (FR-468–FR-477), §3.5 (FR-479–FR-488, §4.108, §4.109), §3.6 (FR-489–FR-500, §4.111–§4.114), §3.9
 * (FR-522–FR-524, §4.122) and docs/guides (publish-and-share, integrate-a-workflow), docs/reference (consumer-api, oauth).
 */
export const marketplacePage: ProductPageContent = {
  path: '/product/marketplace',
  eyebrow: 'Marketplace',
  title: 'Share a workflow.',
  second: 'Publicly, or with the people you invite.',
  lead: 'Publish a version of your pack to the marketplace. Developer apps request access and run it through the consumer API, and you decide who keeps it.',
  sections: [
    {
      id: 'publish',
      eyebrow: 'Versions',
      title: 'Publish a version',
      body: [
        'An Owner publishes the pack as a semver version with release notes. Every pipeline must validate first, and a published version never changes.',
        'Apps run the newest version unless they ask for another, and every run pins the version it started on.',
      ],
      bullets: ['Semver versions with release notes', 'Immutable snapshots with a content hash', 'Runs pinned to their version'],
      docs: docs('Publish and share guide', 'guides/publish-and-share/'),
      preview: 'listing',
    },
    {
      id: 'listings',
      eyebrow: 'Listings',
      title: 'Public or private listings',
      body: [
        'A listing has a summary, a Markdown description and tags. A public listing is open to every signed-in user.',
        'A private listing is visible only to the people you invite by verified email. Everyone else sees nothing at all.',
      ],
      bullets: [
        'Search, tags and filters in the marketplace',
        'The hosts a pack’s tools call, shown on the listing',
        'The five official packs, listed by Tevrin',
        'Unlist to stop new requests while existing access keeps working',
      ],
      docs: docs('The listing, in the Publish and share guide', 'guides/publish-and-share/'),
    },
    {
      id: 'invites',
      eyebrow: 'Invites',
      title: 'Invite the people who may use it',
      body: [
        'A private listing holds up to 200 invited email addresses. Only accounts with that verified email can see it.',
        'Remove an address and that account’s apps lose access at once. Only the pack’s Owners see the list.',
      ],
      bullets: ['Up to 200 invited addresses', 'Matched on verified email only', 'Changes take effect at once'],
      docs: docs('Private invites, in the Publish and share guide', 'guides/publish-and-share/'),
    },
    {
      id: 'control',
      eyebrow: 'Control',
      title: 'Withdraw a pack, or block an app',
      body: [
        'Withdraw a whole pack or one version: new runs are refused and active runs finish. Withdrawing a pack can be undone.',
        'See which apps use your pack, with run counts only, and block any of them. You never see their runs, inputs or secrets.',
      ],
      bullets: ['Withdraw a pack or a version', 'Block and unblock apps', 'Run counts per version for the last 30 days', 'No access to consumers’ runs or inputs'],
      docs: docs('Block, withdraw and restore, in the Publish and share guide', 'guides/publish-and-share/'),
    },
  ],
}

export const developersPage: ProductPageContent = {
  path: '/product/developers',
  eyebrow: 'Developers',
  title: 'Run workflows from your own app.',
  second: 'OAuth credentials and a consumer API.',
  lead: 'Register a developer app, request access to a workflow, and start and read runs from your own software. You decide the gates, in Tevrin or through the API.',
  sections: [
    {
      id: 'apps',
      eyebrow: 'Developer apps',
      title: 'Register an app, get client credentials',
      body: [
        'A developer app is an OAuth client. Create one in Tevrin and get a client id and a secret, shown once and stored only as a hash.',
        'Or register it from code with dynamic client registration (RFC 7591) and a one-time initial access token.',
      ],
      bullets: [
        'OAuth 2.0 client credentials from Tevrin’s own authorization server',
        'Rotate the secret, or disable the app, at any time',
        'Dynamic client registration with a single-use token',
        'See the app’s runs and decide its gates in Tevrin',
      ],
      docs: docs('Integrate a workflow guide', 'guides/integrate-a-workflow/'),
      preview: 'app',
    },
    {
      id: 'scopes',
      eyebrow: 'Scopes',
      title: 'One scope per workflow',
      body: [
        'Each workflow has its own scope. An app requests access from the listing, and its token can carry only the scopes it was granted.',
        'Every call checks the token and the grant, so removed access stops at once.',
      ],
      bullets: ['A scope per workflow, such as pack:acme-triage', 'Grants checked on every request', 'Up to 50 workflows per app'],
      docs: docs('OAuth reference', 'reference/oauth/'),
    },
    {
      id: 'consumer-api',
      eyebrow: 'Consumer API',
      title: 'Start, read and decide runs over HTTP',
      body: [
        'The consumer API lists the workflows your app may use, starts runs with inputs, reads stages, the timeline and artefacts, and decides gates.',
        'An Idempotency-Key makes a retried start safe. A subject keeps each of your users’ runs apart.',
      ],
      bullets: [
        'Versioned by path (/v1), described by an OpenAPI contract',
        'Idempotent run starts for 24 hours',
        'Subjects: one separate workspace per end user',
        'Rate limits and quotas answered with Retry-After',
      ],
      docs: docs('Consumer API reference', 'reference/consumer-api/'),
    },
    {
      id: 'webhooks',
      eyebrow: 'Webhooks',
      title: 'Hear about runs as they change',
      body: [
        'Register up to five HTTPS webhooks per app and choose the events, such as a run finishing or a gate waiting for a decision.',
        'Deliveries are signed with HMAC-SHA256 and retried with back-off.',
      ],
      bullets: ['Run, gate and input events', 'Signed deliveries with a timestamp', 'Five retries over about 15 hours', 'Delivery history on the app’s page'],
      docs: docs('Follow a run, in the Integrate a workflow guide', 'guides/integrate-a-workflow/'),
    },
    {
      id: 'llm-and-secrets',
      eyebrow: 'Keys and secrets',
      title: 'Your app’s LLM key and secrets',
      body: [
        'An app’s runs use the LLM binding its owner sets: a provider, a model and one of the owner’s own connections. The publisher’s keys are never used.',
        'Where a workflow asks for it, the app gives its own secret values. They are encrypted, never shown, and never readable by the publisher.',
      ],
      bullets: ['The LLM binding per app', 'Consumer secrets, confirmed per host', 'Secrets redacted from every record'],
      docs: docs('Secrets and who pays, in the Publish and share guide', 'guides/publish-and-share/'),
    },
  ],
}
