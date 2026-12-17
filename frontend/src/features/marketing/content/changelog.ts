import { docsUrl } from './site-nav'

/**
 * FR-219, FR-222, FR-229: one entry per version, newest first, labelled with its semver release version (0.N.0 for the
 * versions specified as vN). Dates are the merge dates of each version's PR on GitHub (`gh pr view <n> --json mergedAt`):
 * 0.1.0 #1, 0.2.0 #13, 0.3.0 #23 (the last of #16, #20–#23), 0.4.0 #27, 0.5.0 #28. From 0.6.0 on, the version's final
 * PR sets the date (the day it merges and is released, FR-230), since the tagged commit carries it. The newest entry's
 * version must equal backend/Directory.Build.props (scripts/ci/check-version.sh). Highlights come from the version's
 * spec and docs/history/<x.y.z>.md. 0.1.0–0.5.0 shipped under the name AIDE. FR-541: the 1.0.0 entry says "Tevrin Engine"
 * and "Tevrin Build".
 */
export interface ChangelogEntry {
  version: string
  /** ISO date (YYYY-MM-DD) of the merge or release, or null until the version is released. */
  date: string | null
  title: string
  /** Shipped under the old name (0.1.0–0.5.0). */
  asAide: boolean
  highlights: readonly string[]
  specHref: string
}

export const IN_PREVIEW = 'In preview'

export const changelog: readonly ChangelogEntry[] = [
  {
    version: '1.1.0',
    date: null,
    title: 'Packs you can change, and more models',
    asAide: false,
    highlights: [
      'Edit an official pack in your own engine project, and reuse marketplace packs as far as their publishers allow.',
      'Choose a model for each agent from Anthropic, OpenAI, Google Gemini, xAI Grok, Mistral or OpenRouter. Agents with no choice use the project default.',
      'Tevrin Build uses less context and caches prompts, keeps a step\u2019s work when it reaches a limit, can run independent steps in parallel, and can recommend a stack.',
      'Pause runs, set budgets, retry or rerun them, take over at a gate, and let agents call tools on remote MCP servers.',
      'A Settings area with your profile, notifications and connections; publisher pages; Sign in with Tevrin for apps; and an integration skill and MCP server for coding agents.',
      'Breaking: the build project routes /api/projects/{id}/gates and /api/projects/{id}/runs are removed in favour of the pipeline run routes.',
    ],
    specHref: docsUrl('history/1.1.0/'),
  },
  {
    version: '1.0.0',
    date: '2026-12-15',
    title: 'Tevrin Engine and Tevrin Build',
    asAide: false,
    highlights: [
      'Tevrin Engine runs workflows in engine projects, with no repository needed. Tevrin Build runs the software development lifecycle in build projects, now at /build.',
      'The workflow builder lets you create agents, artefact templates, HTTP tools and rules without writing code, and wire them into a pipeline on a drag-and-drop canvas.',
      'The app has a new look. Home opens with what is waiting for you, gate cards say what Approve and Reject will do, and each run is drawn as its pipeline with live stage status.',
      'Publish a pack to the marketplace, for everyone or privately for the people you invite. Developer apps get OAuth client credentials and a scope for each workflow, and run workflows through the consumer API.',
      'A new mark and brand, a new Tevrin site with a sample run on /demo and /pricing (free while in preview), and the docs brought up to date. You sign in through Tevrin’s own identity provider.',
      'Breaking: the Pipeline tab moves out of build projects into engine projects, runs of other packs move to engine projects of their own, and /projects is now /build.',
    ],
    specHref: docsUrl('history/1.0.0/'),
  },
  {
    version: '0.9.0',
    date: '2026-12-03',
    title: 'Four new packs',
    asAide: false,
    highlights: [
      'The job applications pack writes a tailored CV and cover letter for a role. Every claim traces back to your master CV and is checked before you review it. Tevrin sends nothing.',
      'The content studio turns a topic and your pasted sources into a fact-checked YouTube script, with three title and thumbnail ideas to choose from. Tevrin publishes nothing.',
      'The forecasting desk reads a Polymarket market, has three forecasters argue the odds, and scores them against the result when the market resolves.',
      'The market research desk builds bull and bear cases for a US stock from Alpaca price history, checks them against your risk limits and grades the paper decision for 20 trading days. Nothing is traded.',
      'Breaking: API tokens and sign-ins from before 0.8.0, and the old aide configuration names, stop working. See Upgrading to 0.9.0 in the docs.',
    ],
    specHref: docsUrl('history/0.9.0/'),
  },
  {
    version: '0.8.0',
    date: '2026-11-28',
    title: 'Coaching pack and engine features',
    asAide: false,
    highlights: [
      'The last internal traces of the old product name are gone. Existing sign-ins, API tokens and data keep working.',
      'The engine can start and move pipelines itself, on demand, on a schedule or from a signed webhook.',
      'Impulse coaching, the second pipeline pack, turns a training log into a checked weekly plan and a message from the coach.',
      'Pipelines can run stages in parallel, fan out to several agents, route work back, cap revisions and offer variants to choose from.',
      'Validator agents, a feedback store, outcome scoring, follow-ups, map-reduce, conversations and approvals for risky tools and external actions.',
    ],
    specHref: docsUrl('history/0.8.0/'),
  },
  {
    version: '0.7.0',
    date: '2026-11-23',
    title: 'Pipeline engine',
    asAide: false,
    highlights: [
      'Tevrin now runs on a reusable pipeline engine. The software lifecycle is its first pipeline and works exactly as before.',
      'A Pipeline tab on each project shows the run, its stages with timings, the timeline, artifacts and the cost so far.',
      "Replay steps through a run one event at a time, with each agent's input and output and each artifact's diff.",
      'A gate inbox lists every approval waiting for you across your projects.',
      "The tevrin command-line tool is retired. API tokens still work for scripts, and the CLI's source is archived in the docs (Reference → Retired CLI).",
    ],
    specHref: docsUrl('history/0.7.0/'),
  },
  {
    version: '0.6.1',
    date: '2026-11-15',
    title: 'Failure-aware review and a build check before review',
    asAide: false,
    highlights: [
      'New project and release branches start with tevrin/ (existing aide/ branches keep working), and a thin, themed scrollbar in light and dark.',
      'When a build, deploy or CI check fails, review sees the log excerpt and writes a specific fix step with it.',
      'Plans add the deployment config files each platform needs, such as vercel.json, when the plan leaves them out.',
      'Every deterministic finding has a stable id and gets a fix step in the plan, or a waiver Tevrin checks.',
      'More accurate checks: catch-all and file-based routes, files in public/, and dependencies used only at runtime.',
      'A build check before review: when the preview build or CI fails, a build-fix agent plans fixes, with up to 5 fix attempts per cycle.',
    ],
    specHref: docsUrl('history/0.6.1/'),
  },
  {
    version: '0.6.0',
    date: '2026-11-08',
    title: 'Tevrin',
    asAide: false,
    highlights: [
      'The product is now Tevrin. The CLI command is tevrin, and the old command keeps working as a deprecated alias.',
      'A new brand and design system: the hexagon mark, slate surfaces, Geist type, and light and dark themes that follow your OS.',
      'A Home dashboard with a setup checklist, and a tidier app shell.',
      'This public site, and redesigned sign-in and sign-up pages.',
      'A documentation site published to GitHub Pages.',
      'Semver version numbers, with each release tagged and published on GitHub.',
    ],
    specHref: docsUrl('history/0.6.0/'),
  },
  {
    version: '0.5.0',
    date: '2026-11-04',
    title: 'Trackers, co-authorship and stack inference',
    asAide: true,
    highlights: [
      'Issue tracker imports from Jira, Linear, GitHub Issues and GitLab Issues, as read-only snapshots.',
      'Commits, merges and tags credit the accountable person with a Co-authored-by trailer.',
      'An optional Analysis phase: a Stack Analyst infers the stack from an existing repository.',
      'Shared deployment projects: parts on one platform are set up together.',
      'PostgreSQL 18 for the product’s own database.',
    ],
    specHref: docsUrl('history/0.5.0/'),
  },
  {
    version: '0.4.0',
    date: '2026-11-01',
    title: 'Stacks, Git hosts and databases',
    asAide: true,
    highlights: [
      'Stack composition from a versioned catalog, with compatibility rules, replacing presets.',
      'Specialist agents that load a pack skill for their layer.',
      'GitLab and Bitbucket Cloud join GitHub.',
      'Vercel, Netlify, Cloudflare, GitHub Pages, Render and Railway deployments, with preview environments.',
      'Managed databases: Supabase, Render Postgres and Railway Postgres.',
      'LLM provider and model chosen per project, with streaming and continued long answers.',
    ],
    specHref: docsUrl('history/0.4.0/'),
  },
  {
    version: '0.3.0',
    date: '2026-10-24',
    title: 'Next.js and Railway',
    asAide: true,
    highlights: [
      'The web app moved to Next.js, with a Node server that proxies the API and live updates.',
      'Deploys to Railway preview and production environments, defined as code.',
      'Smoke tests after every deploy, from GitHub Actions.',
    ],
    specHref: docsUrl('history/0.3.0/'),
  },
  {
    version: '0.2.0',
    date: '2026-10-22',
    title: 'Release versions and integrations',
    asAide: true,
    highlights: [
      'Semver release versions with internal checkpoints, and new versions after a release.',
      'Import an existing GitHub repository; a Repository Analyst summarises it first.',
      'Read-only repository tools for agents, with secret redaction.',
      'The GitHub App, with short-lived installation tokens and GitHub Releases.',
      'Per-user LLM connections, and Vercel preview and production deployments.',
      'One page per lifecycle stage, with execution and review history.',
    ],
    specHref: docsUrl('history/0.2.0/'),
  },
  {
    version: '0.1.0',
    date: '2026-10-10',
    title: 'The governed lifecycle',
    asAide: true,
    highlights: [
      'The six-phase lifecycle with approval gates in strict, advisory and autonomous modes.',
      'Versioned, hash-checked artifacts with diffs, invalidation and integrity alerts.',
      'Five agents behind one LLM abstraction, with Anthropic, OpenAI and a local model server.',
      'Step-by-step code generation with the Execution Guardian, review cycles, merge and tag.',
      'Live updates, notifications with one-click approval links, admin pages and the CLI.',
    ],
    specHref: docsUrl('history/0.1.0/'),
  },
]

/** "4 Nov 2026" (UTC, so it never shifts a day), or "In preview". */
export function formatChangelogDate(date: string | null): string {
  if (date === null) {
    return IN_PREVIEW
  }
  return new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }).format(
    new Date(`${date}T00:00:00Z`),
  )
}

/** FR-219: the suffix on the 0.1.0–0.5.0 titles. */
export const AS_AIDE = '(as AIDE)'
