import type { Schemas } from '../../../api/client'
import { authDb, nextId } from '../auth'
import { platformDb, type StoredPlatformConnection } from '../platform-connections'
import { problem } from '../problem'
import { type access, currentDeploymentOf, isOwnerLevel, type StoredDeploymentSettings, type StoredProject } from '../projects'
import { bindingOf, capabilitiesOf, type DatabaseCard, type DatabaseProvider, deploymentOf, derivedRow, inventoryOf, makeDatabase, makeTarget, readyTarget, urlsOf } from './factories'
import { type Deployment, deploymentDb, NETLIFY_INSTALL_URL, type Provider, type StoredVercelConnection, type Target, unknownAtPlatform, VERCEL_INSTALL_URL } from './state'

/** FR-436: deployment groups, setup and provisioning jobs, readiness and the rollback rules. */

export type Group = Schemas['DeploymentGroupDto']
type Part = Schemas['DeploymentPart']

const notConfiguredParts = (parts: readonly Part[]): Group['partStatuses'] =>
  parts.flatMap<Group['partStatuses'][number]>((part) =>
    part === 'database'
      ? (['production', 'preview'] as const).map((environment) => ({ part, environment, status: 'not_configured', statusReason: null, resourceId: null }))
      : [{ part, environment: null, status: 'not_configured', statusReason: null, resourceId: null }],
  )

/** A group card before its PUT (`id` null). */
export function makeGroup(provider: Provider, parts: Part[], capability: Group['capability']): Group {
  return {
    id: null,
    provider,
    capability,
    parts,
    name: null,
    binding: null,
    canBind: false,
    sharedResourceId: null,
    sharedResourceUrl: null,
    region: null,
    plan: null,
    status: 'not_configured',
    statusReason: null,
    partStatuses: notConfiguredParts(parts),
    canRetry: false,
    updatedAt: null,
  }
}

/** FR-191 test seed: a group and its parts' empty cards, optionally set up by `connection` (every part ready). */
export function seedDeploymentGroup(
  p: StoredProject,
  { provider, parts, capability = 'project', connection }: { provider: Provider; parts: Part[]; capability?: Group['capability']; connection?: StoredPlatformConnection },
): Group {
  const d = deploymentOf(p)
  for (const part of parts) {
    if (part === 'database') {
      for (const environment of ['production', 'preview'] as const) {
        if (!d.databases.some((x) => x.environment === environment)) {
          d.databases.push(makeDatabase(environment, provider as DatabaseProvider))
        }
      }
    } else if (!d.targets.some((t) => t.component === part)) {
      d.targets.push(makeTarget(part, provider))
    }
  }
  const group = makeGroup(provider, parts, capability)
  d.groups = [...(d.groups ?? []), group]
  if (connection) {
    startGroup(d, group, connection, { name: 'shop', sharedResourceId: capability === 'project' ? 'prj_shop' : null })
    advanceGroups(d)
  }
  return group
}

export function startGroup(d: StoredDeploymentSettings, g: Group, c: StoredPlatformConnection, { name, sharedResourceId }: { name: string; sharedResourceId: string | null }) {
  g.id ??= nextId()
  g.name = name
  g.binding = bindingOf(c)
  g.sharedResourceId = sharedResourceId
  g.sharedResourceUrl = sharedResourceId && g.provider === 'railway' ? `https://railway.com/project/${sharedResourceId}` : sharedResourceId ? `https://dashboard.render.com/project/${sharedResourceId}` : null
  g.status = 'configuring'
  g.statusReason = null
  g.canRetry = false
  g.partStatuses = g.partStatuses.map((s) => ({ ...s, status: 'configuring', statusReason: null }))
  for (const t of d.targets.filter((x) => g.parts.includes(x.component))) {
    t.groupId = g.id
    t.binding = g.binding
    t.status = 'configuring'
  }
  for (const db of g.parts.includes('database') ? d.databases : []) {
    db.groupId = g.id
    db.binding = g.binding
    db.status = 'provisioning'
  }
}

/** FR-190: a group's job and its databases' jobs finish by the next read; one part may fail, and the rest stay ready. */
export function advanceGroups(d: StoredDeploymentSettings) {
  for (const g of d.groups ?? []) {
    if (g.status !== 'configuring') {
      continue
    }
    const failing = deploymentDb.groupPartFailure
    deploymentDb.groupPartFailure = null
    const suffix: Record<Part, string> = { frontend: 'web', backend: 'api', database: 'db' }
    for (const s of g.partStatuses) {
      if (s.status !== 'configuring') {
        continue
      }
      const failed = s.part === failing
      s.status = failed ? 'error' : s.part === 'database' ? 'available' : 'ready'
      s.statusReason = failed ? 'PLATFORM_ERROR' : null
      s.resourceId = failed ? null : `res_${g.name ?? ''}_${suffix[s.part]}${s.environment === 'preview' ? '_preview' : ''}`
      if (s.part === 'database') {
        const db = d.databases.find((x) => x.environment === s.environment)
        if (db) {
          db.status = s.status
          db.resourceId = s.resourceId
          db.name = failed ? null : `${g.name ?? ''}-${suffix.database}`
        }
      } else {
        const t = d.targets.find((x) => x.component === s.part)
        if (t) {
          t.status = failed ? 'error' : 'ready'
          t.resourceId = s.resourceId
          t.name = failed ? null : `${g.name ?? ''}-${suffix[s.part]}`
        }
      }
    }
    const anyError = g.partStatuses.some((s) => s.status === 'error')
    g.status = anyError ? 'error' : 'ready'
    g.canRetry = anyError
  }
}

export const notFound = (what: string) => problem(404, 'NOT_FOUND', what)

export const upstream = () => problem(502, 'UPSTREAM_ERROR', 'The deployment platform could not be reached.')
const VERCEL_PROJECT_NAME = /^(?!.*---)[a-z0-9._-]{1,100}$/
export const ENV_KEY = /^[A-Za-z_][A-Za-z0-9_]{0,255}$/
/** §4.18 secret patterns (EnvInventoryRules.LooksSecret). */
export const SECRET_KEY = /SECRET|SERVICE_?ROLE|PRIVATE|PASSWORD/i
export const SECRET_VALUE = /sb_secret_|sk_live|PRIVATE KEY-----|service_role/

const hostProviderOfOption: Readonly<Record<string, Provider>> = {
  'deploy-vercel': 'vercel',
  'deploy-netlify': 'netlify',
  'deploy-cloudflare': 'cloudflare',
  'deploy-github-pages': 'github_pages',
  'deploy-render': 'render',
  'deploy-railway': 'railway',
}

const databaseProviderOfOption: Readonly<Record<string, DatabaseProvider>> = {
  supabase: 'supabase',
  'render-postgres': 'render',
  'railway-postgres': 'railway',
  external: 'external',
}

/** FR-144, FR-152: a created project's target and database cards, from its composition's hosts (nothing set up yet). */
export function seedHostsFromComposition(p: StoredProject, deploy: Schemas['StackCompositionDto']['deploy'], groups: Schemas['StackCompositionDto']['groups'] = []) {
  const frontend = hostProviderOfOption[deploy.frontendHost ?? '']
  const backend = hostProviderOfOption[deploy.backendHost ?? '']
  const database = databaseProviderOfOption[deploy.databaseHost ?? '']
  if (!frontend && !backend && !database) {
    return
  }
  const d = deploymentOf(p)
  d.targets = [...(frontend ? [makeTarget('frontend', frontend)] : []), ...(backend ? [makeTarget('backend', backend)] : [])]
  d.databases = database ? [makeDatabase('production', database), makeDatabase('preview', database)] : []
  d.groups = groups.map((g) => makeGroup(g.provider, [...g.parts], g.capability))
}

/** FR-88 wizard (`POST /projects` `deployment`): 0.2.0's Vercel flow, now the project's frontend target (FR-144). */
export function applyVercelSetup(
  p: StoredProject,
  userId: string,
  body: { connectionId?: string | null; vercelProjectId?: string | null; create?: Schemas['CreateVercelProjectRequest'] | null },
  /** POST /projects names the field (`deployment.connectionId`). */
  fieldPrefix: string | null = null,
): Response | null {
  const key = fieldPrefix === null ? undefined : { errors: { [`${fieldPrefix}connectionId`]: ['Pick one of your own Vercel connections.'] } }
  if (p.git.mode === 'local') {
    return problem(400, 'VALIDATION', 'Deployment needs a GitHub-backed project.', {
      errors: { provider: ['A Local project cannot deploy to Vercel.'] },
    })
  }
  if (body.vercelProjectId && body.create) {
    return problem(400, 'VALIDATION', 'Send vercelProjectId or create, not both.', {
      errors: { create: ['Link an existing project or create one, not both.'] },
    })
  }
  if (body.create && !VERCEL_PROJECT_NAME.test(body.create.name)) {
    return problem(400, 'VALIDATION', 'The Vercel project name is invalid.', {
      errors: { 'create.name': ['Use up to 100 lowercase letters, digits, ".", "_" or "-", without "---".'] },
    })
  }
  let connection: StoredVercelConnection | undefined
  if (body.connectionId) {
    connection = platformDb.connections.find((c) => c.id === body.connectionId && c.provider === 'vercel')
    if (!connection) {
      return problem(404, 'NOT_FOUND', 'The connection was not found.', key)
    }
    if (connection.userId !== userId) {
      return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connection.', key)
    }
  }
  if (body.vercelProjectId || body.create) {
    if (deploymentDb.down) {
      return upstream()
    }
    if (deploymentDb.gitNotConnected) {
      return problem(409, 'PLATFORM_GIT_NOT_CONNECTED', "Vercel's GitHub App can't access the repository.", {
        installUrl: VERCEL_INSTALL_URL,
        platform: 'vercel',
      })
    }
    if (deploymentDb.planLimit) {
      return problem(409, 'PLATFORM_PLAN_LIMIT', 'A Hobby account cannot deploy an organisation repository.', { platform: 'vercel' })
    }
  }
  const d = deploymentOf(p)
  const name = body.create?.name ?? body.vercelProjectId?.replace(/^prj_/, '') ?? 'app'
  const root = body.create?.rootDirectory?.trim() ?? ''
  d.targets = [
    readyTarget('frontend', 'vercel', name, connection, {
      resourceId: body.vercelProjectId ?? `prj_${nextId().slice(-6)}`,
      rootDirectory: root === '' ? '.' : root,
      productionUrl: null,
    }),
    ...d.targets.filter((t) => t.component !== 'frontend'),
  ]
  return null
}

/** The setup job's progress per target (FR-144): each GET of the settings advances it one step. */
interface PendingSetup {
  steps: string[]
  failure: { errorCode: string; message: string; fixUrl: string | null } | null
  name: string
}

export const pendingSetups = new WeakMap<Target, PendingSetup>()

export function advanceSetups(d: StoredDeploymentSettings) {
  for (const t of d.targets) {
    const pending = pendingSetups.get(t)
    if (!pending || !t.setup) {
      continue
    }
    const next = pending.steps.shift()
    if (next !== undefined) {
      t.setup = { ...t.setup, state: 'running', step: next, startedAt: t.setup.startedAt ?? new Date().toISOString() }
      continue
    }
    pendingSetups.delete(t)
    const completedAt = new Date().toISOString()
    if (pending.failure) {
      t.status = 'error'
      t.statusReason = pending.failure.message
      t.setup = { ...t.setup, state: 'failed', step: null, ...pending.failure, completedAt }
      continue
    }
    t.status = 'ready'
    t.statusReason = null
    t.name = pending.name
    t.resourceId ??= `${t.provider}_${pending.name}`
    Object.assign(t, urlsOf(t.provider, pending.name))
    t.setup = { ...t.setup, state: 'succeeded', step: null, completedAt }
  }
}

interface PendingProvisioning {
  steps: string[]
  failure: { errorCode: string; errorMessage: string } | null
  result: Partial<DatabaseCard>
}

export const pendingProvisionings = new WeakMap<DatabaseCard, PendingProvisioning>()

const databaseLabels: Record<DatabaseProvider, string> = {
  supabase: 'Supabase',
  render: 'Render Postgres',
  railway: 'Railway Postgres',
  external: 'External database',
  fake: 'Fake database',
}

export const databaseLabel = (provider: string) => databaseLabels[provider as DatabaseProvider]

/** FR-152: each settings read moves a database's `database_provisioning` job one step on (as the target setup does). */
export function advanceDatabases(d: StoredDeploymentSettings) {
  for (const db of d.databases) {
    const pending = pendingProvisionings.get(db)
    if (!pending || !db.provisioning) {
      continue
    }
    const next = pending.steps.shift()
    if (next !== undefined) {
      db.provisioning = { ...db.provisioning, state: 'running', step: next, startedAt: db.provisioning.startedAt ?? new Date().toISOString() }
      continue
    }
    pendingProvisionings.delete(db)
    const finishedAt = new Date().toISOString()
    if (pending.failure) {
      db.status = 'error'
      db.provisioning = { ...db.provisioning, state: 'failed', step: null, ...pending.failure, finishedAt }
      continue
    }
    Object.assign(db, { status: 'available', updatedAt: finishedAt, ...pending.result })
    db.provisioning = { ...db.provisioning, state: 'succeeded', step: null, finishedAt }
    // FR-145: the database's derived variable, with its value now (§4.22).
    d.derived = [
      ...d.derived.filter((r) => r.key !== 'DATABASE_URL'),
      derivedRow({
        key: 'DATABASE_URL',
        appliesTo: ['backend'],
        sensitive: true,
        derivedFrom: `managed database (${databaseLabel(db.provider)})`,
        hasValue: true,
        updatedAt: finishedAt,
        syncedAt: finishedAt,
      }),
    ]
  }
}

/** The host, port and database of a connection string, without the user or password (`connectionSummary`). */
export function summaryOf(connectionString: string): string {
  const uri = /^postgres(?:ql)?:\/\/(?:[^@/]*@)?([^/:?]+)(?::(\d+))?\/([^?]*)/.exec(connectionString)
  if (uri) {
    return `${uri[1] ?? ''}:${uri[2] ?? '5432'}/${uri[3] ?? ''}`
  }
  const server = /(?:Server|Host)=([^;]+)/i.exec(connectionString)?.[1] ?? 'unknown'
  const database = /(?:Database|Initial Catalog)=([^;]+)/i.exec(connectionString)?.[1] ?? ''
  return `${server}/${database}`
}

export const newJob = (): NonNullable<DatabaseCard['provisioning']> => ({
  jobId: nextId(),
  state: 'queued',
  step: 'queued',
  errorCode: null,
  errorMessage: null,
  startedAt: null,
  finishedAt: null,
})

export const platformLabel: Record<Provider, string> = {
  vercel: 'Vercel',
  netlify: 'Netlify',
  cloudflare: 'Cloudflare',
  render: 'Render',
  railway: 'Railway',
  github_pages: 'GitHub Pages',
  fake: 'Fake',
}

/** FR-144 verify: the readiness checklist of a target, from the mock's knobs. */
export function readinessOf(p: StoredProject, t: Target): Schemas['ReadinessItemDto'][] {
  const name = platformLabel[t.provider]
  const missing = inventoryOf(p).filter((r) => r.source === 'required' && r.appliesTo.includes(t.component))
  const item = (id: string, state: Schemas['ReadinessState'], message: string, fixUrl: string | null = null) => ({ id, state, message, fixUrl })
  return [
    !t.needsConnection
      ? item('connection', 'ok', "Uses the project's GitHub App installation.")
      : t.binding?.status === 'valid'
        ? item('connection', 'ok', `The ${name} connection is valid.`)
        : item('connection', 'error', `No valid ${name} connection is bound.`),
    deploymentDb.gitNotConnected
      ? item('git_access', 'error', `${name} can't see the repository.`, NETLIFY_INSTALL_URL)
      : item('git_access', 'ok', `${name} can access acme/inventory.`),
    missing.length > 0
      ? item('required_env', 'warning', `Missing: ${missing.map((m) => m.key).join(', ')}.`)
      : item('required_env', 'ok', 'Every required variable has a value.'),
    item('branch_control', 'ok', 'Automatic deploys of tevrin/** are disabled (vercel.json).'),
    t.capabilities.previews
      ? item('preview_environment', 'ok', 'The preview environment is ready.')
      : item('preview_environment', 'na', `${name} has no previews.`),
    item('plan_notes', 'na', 'No plan limits apply.'),
  ]
}

/** A target with a linked resource (FR-144): deployments can run. */
export const configured = (p: StoredProject) => p.deployment?.targets.some((t) => t.resourceId !== null) ?? false

/** §4.20: whether a platform can make an earlier deployment current again (GitHub Pages can't). */
export const canRollBackOn = (platform: Provider) => capabilitiesOf(platform).rollback

/** FR-150, FR-151: why a deployment can't be rolled back to (`null`: it can), in the API's order. */
function blockedReason(p: StoredProject, d: Deployment): string | null {
  if (!canRollBackOn(d.platform)) {
    return 'unsupported'
  }
  if (d.target !== 'production') {
    return 'not_production'
  }
  if (d.status !== 'ready') {
    return 'not_ready'
  }
  if (unknownAtPlatform.has(d.id)) {
    return 'unknown_at_platform'
  }
  return currentDeploymentOf(p, d.component)?.id === d.id ? 'current' : null
}

/** The derived fields of a listed deployment (FR-150, FR-151). */
export function withRollbackState(p: StoredProject, d: Deployment): Deployment {
  const reason = blockedReason(p, d)
  return {
    ...d,
    current: currentDeploymentOf(p, d.component)?.id === d.id,
    canRollback: reason === null,
    rollbackBlockedReason: reason,
  }
}

/** Who may redeploy (FR-90, FR-91): previews need a writer, production an Owner. */
export function mayDeploy(a: Exclude<ReturnType<typeof access>, Response>, target: Schemas['DeploymentEnvironment']) {
  return target === 'preview' ? a.level !== 'viewer' : isOwnerLevel(a)
}

export function userRef(userId: string) {
  const user = authDb.users.find((u) => u.id === userId)
  return { id: userId, name: user?.name ?? 'Unknown' }
}
