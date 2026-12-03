import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../../api/client'
import { nextId } from '../auth'
import { platformDb, type StoredPlatformConnection } from '../platform-connections'
import { problem } from '../problem'
import { access, forbidden, isOwnerLevel, ownerMutation, record } from '../projects'
import { bindingOf, type DatabaseCard, type DatabaseProvider, deploymentOf, envDto, inventoryOf, makeDatabase, makeTarget, settingsDto } from './factories'
import { advanceDatabases, advanceGroups, advanceSetups, databaseLabel, ENV_KEY, type Group, makeGroup, newJob, notFound, pendingProvisionings, pendingSetups, platformLabel, readinessOf, SECRET_KEY, SECRET_VALUE, startGroup, summaryOf, upstream } from './jobs'
import { deploymentDb, type EnvRow, GITHUB_APP_SETTINGS_URL, NETLIFY_INSTALL_URL, type Provider, type Settings, type Target } from './state'

/** FR-436: Settings → Deployment handlers: targets, groups, databases and env (FR-144–FR-146, FR-152, FR-187–FR-192). */

export const deploymentSettingsHandlers = [
  // ---- Settings → Deployment (FR-144–FR-146) ----
  http.get('*/api/projects/:id/settings/deployment', ({ params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    advanceSetups(deploymentOf(a.project))
    advanceDatabases(deploymentOf(a.project))
    advanceGroups(deploymentOf(a.project))
    return HttpResponse.json<Settings>(settingsDto(a.project, a.level === 'owner'))
  }),

  // ---- Deployment groups (FR-187–FR-192) ----
  http.put('*/api/projects/:id/settings/deployment/groups/:provider', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['PutDeploymentGroupRequest']
    const d = deploymentOf(a.project)
    const provider = params.provider as Provider
    const g = d.groups?.find((x) => x.provider === provider)
    const platform = platformLabel[provider]
    if (!g) {
      const reason = 'a group needs at least two parts on the platform'
      return problem(400, 'DEPLOYMENT_GROUP_INVALID', `These parts can't share a ${platform} project: ${reason}.`, { reason })
    }
    if (!body.connectionId) {
      return problem(400, 'VALIDATION', 'The deployment group is invalid.', { errors: { connectionId: [`Choose one of your ${platform} connections.`] } })
    }
    const connection = platformDb.connections.find((c) => c.id === body.connectionId && c.provider === provider)
    if (!connection) {
      return notFound('The connection was not found.')
    }
    if (connection.userId !== a.userId) {
      return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connection.')
    }
    if (!body.create && !body.link) {
      if (g.id === null) {
        return problem(400, 'VALIDATION', 'The deployment group is invalid.', { errors: { create: ['Create a project or link an existing one.'] } })
      }
      if (deploymentDb.rebindUnreachable) {
        return problem(502, 'PLATFORM_ERROR', `This ${platform} connection can't reach the project.`, { platform: provider })
      }
      g.binding = bindingOf(connection)
      for (const row of [...d.targets, ...d.databases].filter((x) => x.groupId === g.id)) {
        row.binding = g.binding
      }
      return HttpResponse.json<Group>(g, { status: 202 })
    }
    if (g.id !== null) {
      return problem(409, 'CONFLICT', 'The group already has platform resources. Remove the group first; Tevrin keeps those resources.')
    }
    if (body.create && deploymentDb.existingProjectNames.includes(body.create.name)) {
      return problem(409, 'PLATFORM_RESOURCE_EXISTS', `${platform} already has a project with that name. Link it instead, or choose another name.`, { platform: provider })
    }
    g.region = body.create?.region ?? null
    g.plan = body.create?.plan ?? null
    const sharedResourceId = g.capability !== 'project' ? null : (body.link?.resourceId ?? `prj_${body.create?.name ?? a.project.slug}`)
    startGroup(d, g, connection, { name: body.create?.name ?? a.project.slug, sharedResourceId })
    return HttpResponse.json<Group>(g, { status: 202 })
  }),

  http.delete('*/api/projects/:id/settings/deployment/groups/:provider', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const d = deploymentOf(a.project)
    const i = d.groups?.findIndex((x) => x.provider === params.provider && x.id !== null) ?? -1
    const g = d.groups?.[i]
    if (!g || !d.groups) {
      return notFound('The group was not found.')
    }
    d.targets = d.targets.map((t) => (t.groupId === g.id ? makeTarget(t.component, t.provider, { rootDirectory: t.rootDirectory, buildConfig: t.buildConfig }) : t))
    d.databases = d.databases.map((x) => (x.groupId === g.id ? makeDatabase(x.environment, x.provider as DatabaseProvider) : x))
    d.groups[i] = makeGroup(g.provider, g.parts, g.capability)
    return new HttpResponse(null, { status: 204 })
  }),

  http.post('*/api/projects/:id/settings/deployment/groups/:provider/retry', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const d = deploymentOf(a.project)
    const g = d.groups?.find((x) => x.provider === params.provider && x.id !== null)
    if (!g) {
      return notFound('The group was not found.')
    }
    if (g.status === 'configuring') {
      return problem(409, 'CONFLICT', 'The group is already being set up.')
    }
    if (!g.canRetry) {
      return problem(409, 'INVALID_STATE', 'No part of the group needs a retry.')
    }
    // FR-190: only the failed or missing parts run again.
    g.partStatuses = g.partStatuses.map((s) => (s.status === 'error' || s.status === 'not_configured' ? { ...s, status: 'configuring', statusReason: null } : s))
    g.status = 'configuring'
    g.canRetry = false
    return HttpResponse.json<Group>(g, { status: 202 })
  }),

  http.put('*/api/projects/:id/settings/deployment/targets/:component', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['PutDeploymentTargetRequest']
    const d = deploymentOf(a.project)
    const t = d.targets.find((x) => x.component === params.component)
    if (!t) {
      return problem(400, 'VALIDATION', 'The component has no deployment host.', {
        errors: { component: ['The composition has no host for this component.'] },
      })
    }
    if (body.provider !== t.provider && !(d.fakeMode && body.provider === 'fake')) {
      return problem(400, 'STACK_INCOMPATIBLE', "These stack choices don't work together.", {
        violations: [
          { layer: `${t.component}Host`, option: body.provider, rule: 'R7', reason: `The composition hosts the ${t.component} on ${platformLabel[t.provider]}` },
        ],
      })
    }
    if (t.provider === 'github_pages' && deploymentDb.pagesPermissionMissing) {
      return problem(409, 'PLATFORM_PERMISSION_MISSING', 'The Tevrin GitHub App lacks the Pages permission.', {
        platform: 'github_pages',
        installUrl: GITHUB_APP_SETTINGS_URL,
      })
    }
    let connection: StoredPlatformConnection | undefined
    if (t.needsConnection) {
      // Every PUT but GitHub Pages names one of the caller's own connections (a rebind included).
      if (!body.connectionId) {
        return problem(400, 'VALIDATION', 'The deployment settings are invalid.', {
          errors: { connectionId: [`Pick one of your own ${platformLabel[t.provider]} connections.`] },
        })
      }
      connection = platformDb.connections.find((c) => c.id === body.connectionId && c.provider === t.provider)
      if (!connection) {
        return notFound('The connection was not found.')
      }
      if (connection.userId !== a.userId) {
        return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connection.')
      }
      if (body.create && body.link) {
        return problem(400, 'VALIDATION', 'The deployment settings are invalid.', { errors: { create: ['Create a resource or link one, not both.'] } })
      }
      // Neither create nor link: a rebind of the existing resource; without one, VALIDATION on `create`.
      if (!body.create && !body.link && !t.resourceId) {
        return problem(400, 'VALIDATION', 'The deployment settings are invalid.', { errors: { create: ['Create a resource or link an existing one.'] } })
      }
      // The backend follows Vercel's naming rules; the mock only checks non-empty and up to 100 characters.
      if (body.create && (body.create.name.trim() === '' || body.create.name.length > 100)) {
        return problem(400, 'VALIDATION', 'The deployment settings are invalid.', {
          errors: { 'create.name': ['Enter a name of up to 100 characters.'] },
        })
      }
      if (deploymentDb.down) {
        return upstream()
      }
    }
    if (connection) {
      t.binding = bindingOf(connection)
    }
    const name = body.create?.name ?? body.link?.resourceId.replace(/^[a-z]+_/, '') ?? t.name ?? `${a.project.slug}-${t.component}`
    if (body.link) {
      t.resourceId = body.link.resourceId
    }
    t.groupId = body.groupId ?? null
    t.status = 'configuring'
    t.statusReason = null
    t.setup = { jobId: nextId(), state: 'queued', step: 'queued', errorCode: null, message: null, fixUrl: null, startedAt: null, completedAt: null }
    const failure = deploymentDb.gitNotConnected
      ? {
          errorCode: 'PLATFORM_GIT_NOT_CONNECTED',
          message: `${platformLabel[t.provider]}'s GitHub App can't access acme/inventory.`,
          fixUrl: NETLIFY_INSTALL_URL,
        }
      : deploymentDb.planLimit
        ? { errorCode: 'PLATFORM_PLAN_LIMIT', message: 'A private organisation repository needs the Pro plan.', fixUrl: null }
        : null
    const rebind = !body.create && !body.link
    pendingSetups.set(t, { steps: rebind ? ['linking'] : [body.link ? 'linking' : 'creating', 'syncing_env'], failure, name })
    return HttpResponse.json<Target>({ ...t, canBind: t.needsConnection }, { status: 202 })
  }),

  http.delete('*/api/projects/:id/settings/deployment/targets/:component', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const d = deploymentOf(a.project)
    const i = d.targets.findIndex((x) => x.component === params.component)
    const t = d.targets[i]
    if (!t) {
      return notFound('The target was not found.')
    }
    d.targets[i] = makeTarget(t.component, t.provider, {
      hostOption: t.hostOption,
      rootDirectory: t.rootDirectory,
      buildConfig: t.buildConfig,
      fakeMode: t.fakeMode,
      implementedForReal: t.implementedForReal,
    })
    return new HttpResponse(null, { status: 204 })
  }),

  // ---- Managed databases (FR-152, §4.21) ----
  http.put('*/api/projects/:id/settings/deployment/databases/:environment', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['PutManagedDatabaseRequest']
    const d = deploymentOf(a.project)
    const db = d.databases.find((x) => x.environment === params.environment)
    if (!db) {
      return problem(400, 'VALIDATION', 'The environment has no database host.', {
        errors: { environment: ['The composition has no database host.'] },
      })
    }
    if (body.provider !== db.provider && !(d.fakeMode && body.provider === 'fake')) {
      return problem(400, 'STACK_INCOMPATIBLE', "These stack choices don't work together.", {
        violations: [{ layer: 'database', option: body.provider, rule: 'R7', reason: `The composition's database is ${databaseLabel(db.provider)}` }],
      })
    }
    if (db.provisioning?.state === 'queued' || db.provisioning?.state === 'running') {
      return problem(409, 'CONFLICT', 'The database is being set up.')
    }
    const invalid = (field: string, message: string) =>
      problem(400, 'VALIDATION', 'The database settings are invalid.', { errors: { [field]: [message] } })
    let result: Partial<DatabaseCard>
    let steps: string[]
    if (db.provider === 'external') {
      const cs = body.external?.connectionString.trim() ?? ''
      if (!/^postgres(ql)?:\/\/\S+$/.test(cs) && !cs.includes('=')) {
        return invalid('external.connectionString', 'Enter a postgres:// URI or an ADO.NET connection string.')
      }
      result = { connectionSummary: summaryOf(cs), name: null, resourceId: null }
      steps = ['syncing_env']
    } else {
      if (db.needsConnection) {
        if (!body.connectionId) {
          return invalid('connectionId', `Pick one of your own ${databaseLabel(db.provider)} connections.`)
        }
        const connection = platformDb.connections.find((c) => c.id === body.connectionId && c.provider === db.provider)
        if (!connection) {
          return notFound('The connection was not found.')
        }
        if (connection.userId !== a.userId) {
          return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connection.')
        }
        db.binding = bindingOf(connection)
      }
      if (body.create && body.link) {
        return invalid('create', 'Create a database or link one, not both.')
      }
      if (!body.create && !body.link && !db.resourceId) {
        return invalid('create', 'Create a database or link an existing one.')
      }
      if (deploymentDb.down) {
        return upstream()
      }
      const name = body.create?.name ?? (body.link ? `linked-${body.link.resourceId}` : (db.name ?? `${a.project.slug}-db`))
      const region = body.create?.region ?? (db.provider === 'supabase' ? 'eu-west-2' : 'oregon')
      const plan = body.create?.plan ?? (db.provider === 'railway' ? null : 'free')
      const resourceId = body.link?.resourceId ?? db.resourceId ?? `${db.provider === 'render' ? 'dpg-' : ''}${nextId().slice(-8)}`
      result = {
        name,
        resourceId,
        region,
        plan,
        resourceUrl: `https://dashboard.example.com/${db.provider}/${resourceId}`,
        connectionSummary: `${db.provider}.example.com:5432/${name.replace(/-/g, '_')}`,
        ...(db.provider === 'render' && plan === 'free'
          ? { warnings: ['render_free_expiry'], expiresAt: new Date(Date.now() + 30 * 24 * 3600 * 1000).toISOString() }
          : {}),
        ...(db.provider === 'supabase' && plan === 'free' ? { warnings: ['supabase_free_pausing'] } : {}),
      }
      steps = [body.link ? 'linking' : 'creating', 'waiting', 'syncing_env']
    }
    db.groupId = body.groupId ?? null
    db.status = 'provisioning'
    db.updatedAt = new Date().toISOString()
    db.provisioning = newJob()
    pendingProvisionings.set(db, { steps, failure: deploymentDb.provisioningFailure, result })
    return HttpResponse.json<DatabaseCard>({ ...db, canBind: db.needsConnection }, { status: 202 })
  }),

  http.delete('*/api/projects/:id/settings/deployment/databases/:environment', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const d = deploymentOf(a.project)
    const i = d.databases.findIndex((x) => x.environment === params.environment)
    const db = d.databases[i]
    if (!db) {
      return notFound('The database was not found.')
    }
    d.databases[i] = makeDatabase(db.environment, db.provider as DatabaseProvider, { hostOption: db.hostOption, inComposition: db.inComposition })
    d.derived = d.derived.map((r) => (r.key === 'DATABASE_URL' ? { ...r, hasValue: false, syncedAt: null } : r))
    return new HttpResponse(null, { status: 204 })
  }),

  http.post('*/api/projects/:id/settings/deployment/databases/:environment/restore', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const d = deploymentOf(a.project)
    const db = d.databases.find((x) => x.environment === params.environment)
    if (!db || db.status === 'not_configured') {
      return problem(409, 'DEPLOYMENT_NOT_CONFIGURED', 'The database is not set up.')
    }
    if (!db.canRestore) {
      return problem(409, 'DEPLOYMENT_ACTION_UNSUPPORTED', 'The platform cannot restore this database.', { platform: db.provider })
    }
    if (!db.paused) {
      return problem(409, 'CONFLICT', 'The database is not paused.')
    }
    if (deploymentDb.down) {
      return upstream()
    }
    db.paused = false
    db.canRestore = false
    db.status = 'provisioning'
    db.provisioning = newJob()
    pendingProvisionings.set(db, { steps: ['waiting'], failure: null, result: {} })
    return HttpResponse.json<DatabaseCard>({ ...db, canBind: db.needsConnection }, { status: 202 })
  }),

  http.post('*/api/projects/:id/settings/deployment/targets/:component/verify', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const t = deploymentOf(a.project).targets.find((x) => x.component === params.component)
    if (!t) {
      return notFound('The target was not found.')
    }
    t.readiness = readinessOf(a.project, t)
    if (t.status === 'ready' && t.readiness.some((r) => r.state === 'error')) {
      t.status = 'attention'
    }
    return HttpResponse.json<Schemas['DeploymentVerifyDto']>({ target: { ...t, canBind: t.needsConnection }, items: t.readiness })
  }),

  http.get('*/api/projects/:id/settings/deployment/env', ({ params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    if (!isOwnerLevel(a)) {
      return forbidden()
    }
    return HttpResponse.json<EnvRow[]>(inventoryOf(a.project))
  }),

  http.put('*/api/projects/:id/settings/deployment/env/:key', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['PutDeploymentEnvRequest']
    const key = String(params.key)
    const d = deploymentOf(a.project)
    const isPublic = (d.publicPrefix !== null && key.startsWith(d.publicPrefix)) || (body.public ?? false)
    const errors: Record<string, string[]> = {}
    if (!ENV_KEY.test(key)) {
      errors.key = ['Use letters, digits and "_", not starting with a digit.']
    }
    if (body.targets.length === 0) {
      errors.targets = ['Choose preview, production or both.']
    }
    if (!body.value) {
      errors.value = ['The value is required.']
    }
    if (body.appliesTo?.length === 0) {
      errors.appliesTo = ['Choose frontend, backend or both, each once.']
    }
    if (d.derived.some((r) => r.key === key)) {
      errors.key = [`Tevrin derives ${key} from the deployment targets; it can't be set by hand.`]
    }
    const secret = isPublic && (SECRET_KEY.test(key) || SECRET_VALUE.test(body.value))
    if (secret) {
      errors.public = ["Secret values can't be public."]
    }
    if (Object.keys(errors).length > 0) {
      return problem(
        400,
        'VALIDATION',
        secret ? "The environment variable is invalid: secret values can't be public." : 'The environment variable is invalid.',
        { errors },
      )
    }
    const env = (a.project.deploymentEnv ??= [])
    const now = new Date().toISOString()
    let v = env.find((e) => e.key === key)
    if (!v) {
      v = {
        key,
        appliesTo: [],
        environments: [],
        sensitive: false,
        public: false,
        source: 'user',
        derivedFrom: null,
        description: null,
        hasValue: true,
        updatedAt: now,
        syncedAt: null,
        syncError: null,
        value: '',
      }
      env.push(v)
    }
    v.value = body.value
    v.environments = [...body.targets]
    v.appliesTo = [...(body.appliesTo ?? ['frontend'])]
    v.sensitive = body.sensitive ?? false
    v.public = isPublic
    v.updatedAt = now
    if (deploymentDb.envSyncFails) {
      v.syncedAt = null
      v.syncError = 'Render answered 500 while saving the variable.'
      return upstream()
    }
    v.syncedAt = now
    v.syncError = null
    return HttpResponse.json<EnvRow>(envDto(v))
  }),

  http.delete('*/api/projects/:id/settings/deployment/env/:key', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const env = a.project.deploymentEnv ?? []
    const v = env.find((e) => e.key === params.key)
    if (!v) {
      return notFound('The environment variable was not found.')
    }
    if (deploymentDb.envDeleteFails) {
      return upstream()
    }
    a.project.deploymentEnv = env.filter((e) => e !== v)
    return new HttpResponse(null, { status: 204 })
  }),
]
