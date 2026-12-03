import type { Schemas } from '../../../api/client'
import { authDb, nextId } from '../auth'
import { seedPlatformConnection, type StoredPlatformConnection } from '../platform-connections'
import { currentVersionOf, type StoredDeploymentSettings, type StoredEnvVar, type StoredProject } from '../projects'
import type { Component, Deployment, EnvRow, Provider, Settings, StoredVercelConnection, Target } from './state'

/** FR-436: deployment settings, targets, databases, env and deployment factories and seeds. */

/** §4.20 capabilities per provider. */
export function capabilitiesOf(provider: Provider): Schemas['DeploymentCapabilitiesDto'] {
  switch (provider) {
    case 'github_pages':
      return { shaPinned: false, previews: false, rollback: false, perEnvironmentVariables: false, runtimeSecrets: false }
    case 'netlify':
      return { shaPinned: true, previews: true, rollback: true, perEnvironmentVariables: true, runtimeSecrets: false }
    case 'railway':
    case 'cloudflare':
      return { shaPinned: false, previews: true, rollback: true, perEnvironmentVariables: true, runtimeSecrets: true }
    case 'render':
    case 'vercel':
    case 'fake':
      return { shaPinned: true, previews: true, rollback: true, perEnvironmentVariables: true, runtimeSecrets: true }
  }
}

const emptyBuild = (): Schemas['DeploymentBuildConfigDto'] => ({
  framework: null,
  buildCommand: null,
  outputDirectory: null,
  startCommand: null,
  dockerfilePath: null,
  healthCheckPath: null,
  preDeployCommand: null,
})

/** Platform items say "not checked yet" until verify (FR-144). */
const uncheckedReadiness = (): Schemas['ReadinessItemDto'][] => [
  { id: 'connection', state: 'na', message: 'Not checked yet. Select Verify.', fixUrl: null },
]

/** A target card as the API builds it; the composition's host for `component` is `provider`. */
export function makeTarget(component: Component, provider: Provider, overrides: Partial<Target> = {}): Target {
  return {
    component,
    provider,
    hostOption: provider === 'github_pages' ? 'deploy-github-pages' : `deploy-${provider}`,
    inComposition: true,
    needsConnection: provider !== 'github_pages',
    binding: null,
    canBind: false,
    resourceId: null,
    name: null,
    rootDirectory: component === 'frontend' ? 'frontend' : 'backend',
    buildConfig: emptyBuild(),
    productionUrl: null,
    previewUrl: null,
    status: 'not_configured',
    statusReason: null,
    setup: null,
    capabilities: capabilitiesOf(provider),
    readiness: uncheckedReadiness(),
    implementedForReal: provider === 'vercel',
    fakeMode: false,
    ...overrides,
  }
}

const emptyOrigin = (): Schemas['DeploymentOriginModelDto'] => ({ model: null, packModel: null, options: [], explanation: null })

export type DatabaseCard = Schemas['DeploymentDatabaseDto']
export type DatabaseProvider = Schemas['ManagedDatabaseProvider']

/** The composition's host option id of each database provider (the card's `hostOption`). */
const databaseHostOptions: Record<DatabaseProvider, string> = {
  supabase: 'supabase',
  render: 'render-postgres',
  railway: 'railway-postgres',
  external: 'external',
  fake: 'fake',
}

/** FR-152: a database card, not set up yet unless overridden. */
export function makeDatabase(
  environment: Schemas['DeploymentEnvironment'],
  provider: DatabaseProvider,
  overrides: Partial<DatabaseCard> = {},
): DatabaseCard {
  return {
    environment,
    provider,
    status: 'not_configured',
    hostOption: databaseHostOptions[provider],
    inComposition: true,
    needsConnection: provider !== 'external' && provider !== 'fake',
    binding: null,
    canBind: false,
    resourceId: null,
    name: null,
    region: null,
    plan: null,
    expiresAt: null,
    paused: false,
    canRestore: false,
    resourceUrl: null,
    connectionSummary: null,
    missingPermissions: [],
    provisioning: null,
    warnings: [],
    updatedAt: null,
    resetRecommended: false,
    ...overrides,
  }
}

/** Deployment settings of a project; unset: no deployment hosts in the composition. */
export function deploymentOf(p: StoredProject): StoredDeploymentSettings {
  p.deployment ??= { targets: [], databases: [], publicPrefix: null, originModel: emptyOrigin(), required: [], derived: [], fakeMode: false }
  return p.deployment
}

/** FR-87, FR-142: a Vercel platform connection (`teamSlug` makes it team-scoped). */
export function seedVercelConnection(
  overrides: Partial<Omit<StoredVercelConnection, 'metadata' | 'provider'>> &
    Pick<StoredVercelConnection, 'userId'> & { teamSlug?: string | null },
): StoredVercelConnection {
  const { teamSlug = null, ...rest } = overrides
  return seedPlatformConnection({
    label: 'Vercel token',
    token: overrides.token ?? `vcp_test${nextId().slice(-4)}`,
    ...rest,
    provider: 'vercel',
    metadata: { teamSlug, teamId: teamSlug ? `team_${teamSlug}` : null },
  })
}

export function bindingOf(c: StoredPlatformConnection): Schemas['DeploymentTargetBindingDto'] {
  const user = authDb.users.find((u) => u.id === c.userId)
  return {
    connectionId: c.id,
    label: c.label,
    last4: c.last4,
    accountName: c.metadata.teamSlug ?? c.accountName,
    boundBy: { id: c.userId, name: user?.name ?? 'Unknown' },
    status: c.status,
  }
}

const hostSuffix: Record<Provider, string> = {
  vercel: 'vercel.app',
  netlify: 'netlify.app',
  cloudflare: 'workers.dev',
  render: 'onrender.com',
  railway: 'up.railway.app',
  github_pages: 'github.io',
  fake: 'vercel.test',
}

export const urlsOf = (provider: Provider, name: string) =>
  provider === 'github_pages'
    ? { productionUrl: `https://acme.github.io/${name}`, previewUrl: null }
    : { productionUrl: `https://${name}.${hostSuffix[provider]}`, previewUrl: `https://${name}-preview.${hostSuffix[provider]}` }

/** A set-up target: bound (when it needs a connection), resource linked, ready. */
export function readyTarget(
  component: Component,
  provider: Provider,
  name: string,
  connection?: StoredPlatformConnection,
  overrides: Partial<Target> = {},
): Target {
  return makeTarget(component, provider, {
    binding: connection ? bindingOf(connection) : null,
    resourceId: `${provider}_${name}`,
    name,
    ...urlsOf(provider, name),
    status: 'ready',
    setup: {
      jobId: nextId(),
      state: 'succeeded',
      step: null,
      errorCode: null,
      message: null,
      fixUrl: null,
      startedAt: '2026-09-02T10:00:00Z',
      completedAt: '2026-09-02T10:00:30Z',
    },
    ...overrides,
  })
}

/**
 * Sets a project up with a ready Vercel frontend target (the 0.2.0 shape most deployment tests need): bound to
 * `connection` (if any) and linked to the Vercel project `inventory`.
 */
export function seedDeploymentSettings(
  p: StoredProject,
  init: { connection?: StoredVercelConnection; settings?: Partial<StoredDeploymentSettings> } = {},
): StoredDeploymentSettings {
  const d = deploymentOf(p)
  d.targets = [
    readyTarget('frontend', 'vercel', 'inventory', init.connection, {
      buildConfig: { ...emptyBuild(), framework: 'nextjs', buildCommand: 'npm run build' },
    }),
  ]
  d.originModel = {
    model: 'same-origin',
    packModel: 'same-origin',
    options: ['same-origin'],
    explanation: 'One Next.js app serves the pages and the API.',
  }
  d.publicPrefix = 'NEXT_PUBLIC_'
  Object.assign(d, init.settings)
  return d
}

export const derivedRow = (overrides: Partial<EnvRow> & Pick<EnvRow, 'key' | 'derivedFrom'>): EnvRow => ({
  appliesTo: ['frontend'],
  environments: ['preview', 'production'],
  sensitive: false,
  public: false,
  source: 'derived',
  description: null,
  hasValue: false,
  updatedAt: null,
  syncedAt: null,
  syncError: null,
  ...overrides,
})

/**
 * FR-144–FR-146 fixture: a React SPA on Netlify and an ASP.NET API on Render, in Fake mode, origin model `proxy`,
 * Render Postgres per environment (placeholders until managed databases), with derived and required variables.
 * `configured`: both targets set up (bound to the given connections).
 */
export function seedNetlifyRenderTargets(
  p: StoredProject,
  init: { configured?: boolean; netlify?: StoredPlatformConnection; render?: StoredPlatformConnection } = {},
): StoredDeploymentSettings {
  const d = deploymentOf(p)
  const feBuild = { ...emptyBuild(), framework: 'vite', buildCommand: 'npm run build', outputDirectory: 'dist' }
  const beBuild = {
    ...emptyBuild(),
    dockerfilePath: 'backend/Dockerfile',
    healthCheckPath: '/api/health/ready',
    preDeployCommand: '/app/efbundle --connection "$DATABASE_URL"',
  }
  const common = { fakeMode: true, implementedForReal: true }
  d.fakeMode = true
  d.targets = init.configured
    ? [
        readyTarget('frontend', 'netlify', 'inventory-web', init.netlify, { buildConfig: feBuild, ...common }),
        readyTarget('backend', 'render', 'inventory-api', init.render, { buildConfig: beBuild, ...common }),
      ]
    : [
        makeTarget('frontend', 'netlify', { buildConfig: feBuild, ...common }),
        makeTarget('backend', 'render', { buildConfig: beBuild, ...common }),
      ]
  d.databases = [makeDatabase('production', 'render'), makeDatabase('preview', 'render')]
  d.publicPrefix = 'VITE_'
  d.originModel = {
    model: 'proxy',
    packModel: 'same-origin',
    options: ['proxy', 'cross-origin'],
    explanation: 'Netlify rewrites /api/* to the backend (API_ORIGIN), so the browser only talks to the frontend origin.',
  }
  d.required = [
    {
      key: 'JWT_SIGNING_KEY',
      appliesTo: ['backend'],
      environments: ['preview', 'production'],
      sensitive: true,
      public: false,
      description: 'Signs the API tokens (be-aspnet).',
    },
  ]
  d.derived = [
    derivedRow({
      key: 'API_ORIGIN',
      derivedFrom: 'the backend target on Render',
      hasValue: init.configured === true,
      updatedAt: init.configured ? '2026-09-02T10:00:30Z' : null,
      syncedAt: init.configured ? '2026-09-02T10:00:31Z' : null,
    }),
    derivedRow({ key: 'DATABASE_URL', appliesTo: ['backend'], sensitive: true, derivedFrom: 'Render Postgres (production)' }),
  ]
  return d
}

/**
 * FR-152, FR-153 fixture: a Supabase BaaS project (data pack `data-supabase`, a React SPA on Vercel, no backend) with a
 * Supabase database card per environment (overridable) and the Supabase-derived frontend variables.
 */
export function seedSupabaseBaas(
  p: StoredProject,
  init: { production?: Partial<Schemas['DeploymentDatabaseDto']>; preview?: Partial<Schemas['DeploymentDatabaseDto']> } = {},
): StoredDeploymentSettings {
  p.stackPacks = ['fe-react', 'data-supabase']
  const d = deploymentOf(p)
  d.targets = [makeTarget('frontend', 'vercel', { implementedForReal: true })]
  d.databases = [makeDatabase('production', 'supabase', init.production), makeDatabase('preview', 'supabase', init.preview)]
  d.publicPrefix = 'VITE_'
  d.derived = [
    derivedRow({
      key: 'VITE_SUPABASE_URL',
      appliesTo: ['frontend'],
      public: true,
      derivedFrom: 'Supabase project (production)',
      hasValue: init.production?.status === 'available',
    }),
    derivedRow({ key: 'VITE_SUPABASE_PUBLISHABLE_KEY', appliesTo: ['frontend'], public: true, derivedFrom: 'Supabase publishable key' }),
  ]
  return d
}

/**
 * FR-143, FR-146 fixture: a React SPA on GitHub Pages (no connection: the project's GitHub App) with a backend on
 * Railway; origin model `cross-origin`.
 */
export function seedGitHubPagesTargets(p: StoredProject): StoredDeploymentSettings {
  const d = deploymentOf(p)
  d.targets = [
    makeTarget('frontend', 'github_pages', {
      buildConfig: { ...emptyBuild(), framework: 'vite', buildCommand: 'npm run build', outputDirectory: 'dist' },
      implementedForReal: true,
    }),
    makeTarget('backend', 'railway', { implementedForReal: false }),
  ]
  d.publicPrefix = 'VITE_'
  d.originModel = {
    model: 'cross-origin',
    packModel: 'cross-origin',
    options: ['cross-origin'],
    explanation:
      'The SPA calls the API at VITE_API_BASE_URL (set at build time); the API allows the Pages origin in CORS_ALLOWED_ORIGINS.',
  }
  d.derived = [
    derivedRow({
      key: 'VITE_API_BASE_URL',
      environments: ['production'],
      public: true,
      derivedFrom: 'the backend target on Railway (production)',
    }),
    derivedRow({
      key: 'CORS_ALLOWED_ORIGINS',
      appliesTo: ['backend'],
      environments: ['production'],
      derivedFrom: 'the frontend target on GitHub Pages',
    }),
  ]
  return d
}

export function seedEnvVar(p: StoredProject, overrides: Partial<StoredEnvVar> & Pick<StoredEnvVar, 'key'>): StoredEnvVar {
  const env = (p.deploymentEnv ??= [])
  const v: StoredEnvVar = {
    appliesTo: ['frontend'],
    environments: ['preview', 'production'],
    sensitive: false,
    public: false,
    source: 'user',
    derivedFrom: null,
    description: null,
    hasValue: true,
    updatedAt: '2026-09-02T10:00:00Z',
    syncedAt: '2026-09-02T10:00:01Z',
    syncError: null,
    value: 'value',
    ...overrides,
  }
  env.push(v)
  return v
}

let deploymentClock = Date.parse('2026-09-05T10:00:00Z')

/** FR-150: the row a rollback records is `promote` on Vercel (0.2.0 wording), `rollback` elsewhere. */
export const rollbackTrigger = (platform: Provider): 'promote' | 'rollback' =>
  platform === 'vercel' || platform === 'fake' ? 'promote' : 'rollback'

/**
 * Appends a deployment. Defaults: a ready preview of the frontend on Vercel at the current version by Tevrin, one minute
 * after the previous one. `current`, `canRollback` and `rollbackBlockedReason` are worked out when it is listed.
 */
export function seedDeployment(p: StoredProject, overrides: Partial<Deployment> = {}): Deployment {
  const list = (p.deployments ??= [])
  deploymentClock += 60_000
  const version = currentVersionOf(p)
  const sha = overrides.gitSha ?? `${String(list.length + 1).padStart(2, '0')}a9c1d8e7b6a5f4e3d2c1b0a9f8e7d6c5b4a3f`.slice(0, 40)
  const target = overrides.target ?? 'preview'
  const platform = overrides.platform ?? overrides.provider ?? 'vercel'
  const trigger = overrides.trigger ?? 'auto'
  const d: Deployment = {
    id: nextId(),
    target,
    provider: platform,
    component: 'frontend',
    platform,
    kind: trigger === 'promote' ? 'promote' : trigger === 'rollback' ? 'rollback' : 'deploy',
    current: false,
    canRollback: false,
    rollbackBlockedReason: null,
    olderThanLatestMigration: null,
    status: 'ready',
    url: `https://inventory-${sha.slice(0, 8)}.${platform === 'vercel' ? 'vercel.app' : 'example.app'}`,
    inspectorUrl: null,
    gitRef: target === 'production' ? 'main' : (version?.branchName ?? 'aide/project/v0.1.0'),
    gitSha: sha,
    releaseVersionId: version?.id ?? '',
    releaseVersion: version?.version ?? '0.1.0',
    releaseId: null,
    errorCode: null,
    errorMessage: null,
    buildLogTail: null,
    trigger,
    triggeredBy: null,
    promotedFromDeploymentId: null,
    createdAt: new Date(deploymentClock).toISOString(),
    readyAt: overrides.status && overrides.status !== 'ready' ? null : new Date(deploymentClock + 45_000).toISOString(),
    ...overrides,
  }
  list.push(d)
  return d
}

export const envDto = (v: StoredEnvVar): EnvRow => ({
  key: v.key,
  appliesTo: [...v.appliesTo],
  environments: [...v.environments],
  sensitive: v.sensitive,
  public: v.public,
  source: v.source,
  derivedFrom: v.derivedFrom,
  description: v.description,
  hasValue: v.hasValue,
  updatedAt: v.updatedAt,
  syncedAt: v.syncedAt,
  syncError: v.syncError,
})

/** The env inventory (FR-145): user rows, derived rows, and the pack-required keys that have no user value. */
export function inventoryOf(p: StoredProject): EnvRow[] {
  const d = deploymentOf(p)
  const user = (p.deploymentEnv ?? []).map(envDto)
  const required = d.required
    .filter((r) => !user.some((u) => u.key === r.key))
    .map<EnvRow>((r) => ({
      ...r,
      appliesTo: [...r.appliesTo],
      environments: [...r.environments],
      source: 'required',
      derivedFrom: null,
      hasValue: false,
      updatedAt: null,
      syncedAt: null,
      syncError: null,
    }))
  return [...user, ...d.derived.map((r) => ({ ...r })), ...required].sort((x, y) => x.key.localeCompare(y.key))
}

export function settingsDto(p: StoredProject, owner: boolean): Settings {
  const d = deploymentOf(p)
  return {
    targets: d.targets.map((t) => ({ ...t, canBind: owner && t.needsConnection, readiness: t.readiness.map((r) => ({ ...r })) })),
    databases: d.databases.map((db) => ({
      ...db,
      canBind: owner && db.needsConnection,
      missingPermissions: [...db.missingPermissions],
      warnings: [...db.warnings],
    })),
    env: { publicPrefix: d.publicPrefix, variables: inventoryOf(p) },
    originModel: { ...d.originModel, options: [...d.originModel.options] },
    canManage: owner,
    fakeMode: d.fakeMode,
    groups: (d.groups ?? []).map((g) => ({ ...g, canBind: owner, canRetry: owner && g.canRetry, partStatuses: g.partStatuses.map((s) => ({ ...s })) })),
  }
}
