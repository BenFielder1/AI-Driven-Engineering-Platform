import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../../api/client'
import { antiforgeryFailure, nextId } from '../auth'
import { problem } from '../problem'
import { access, forbidden, ownerMutation, record } from '../projects'
import { type DatabaseProvider, deploymentOf, rollbackTrigger, seedDeployment } from './factories'
import { canRollBackOn, configured, mayDeploy, notFound, userRef, withRollbackState } from './jobs'
import { makeRollout, previewOf, resetMethods, rolloutStepOf } from './preview'
import { type Deployment, deploymentDb, type PreviewEnvironment, previewEnvironments, type Rollout, unknownAtPlatform } from './state'

/** FR-436: deployment handlers: list, preview, redeploy and rollback (FR-90, FR-91, FR-147–FR-150). */

export const deploymentRunHandlers = [
  // ---- Deployments (FR-90, FR-91) ----
  http.get('*/api/projects/:id/deployments', ({ request, params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    const q = new URL(request.url).searchParams
    const environment = q.get('environment') ?? q.get('target')
    const component = q.get('component')
    const versionId = q.get('releaseVersionId')
    const p = a.project
    return HttpResponse.json<Deployment[]>(
      [...(p.deployments ?? [])]
        .filter((d) => !environment || d.target === environment)
        .filter((d) => !component || d.component === component)
        .filter((d) => !versionId || d.releaseVersionId === versionId)
        .sort((x, y) => y.createdAt.localeCompare(x.createdAt))
        .map((d) => withRollbackState(p, d)),
    )
  }),

  // ---- Preview environment (FR-147) and preview database reset (FR-148) ----
  http.get('*/api/projects/:id/deployments/preview', ({ params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    return HttpResponse.json<PreviewEnvironment>(previewOf(a.project))
  }),

  http.post('*/api/projects/:id/deployments/preview', async ({ request, params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    await record(request)
    if (a.level === 'viewer') {
      return forbidden()
    }
    if (!configured(a.project) && a.project.previewMigrationsEnabled !== true) {
      return problem(409, 'DEPLOYMENT_NOT_CONFIGURED', 'The project has no deployment settings.')
    }
    const stored = previewEnvironments.get(a.project.id)
    if (stored?.env.databaseDiverged) {
      return problem(409, 'PREVIEW_DATABASE_DIVERGED', 'The preview database has migrations the version branch no longer has.')
    }
    const created = seedDeployment(a.project, {
      target: 'preview',
      status: 'queued',
      url: null,
      trigger: 'manual',
      triggeredBy: userRef(a.userId),
      createdAt: new Date().toISOString(),
    })
    const rollout = makeRollout(a.project, {
      gitRef: created.gitRef,
      gitSha: created.gitSha,
      releaseVersionId: created.releaseVersionId,
      steps: [rolloutStepOf(created)],
      requestedAt: created.createdAt,
    })
    if (stored) {
      stored.env.current = rollout
      stored.progression = []
    }
    return HttpResponse.json<Rollout>(rollout, { status: 202 })
  }),

  http.post('*/api/projects/:id/settings/deployment/databases/preview/reset', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    const db = deploymentOf(a.project).databases.find((x) => x.environment === 'preview')
    if (!db || db.status === 'not_configured') {
      return notFound('The project has no preview database.')
    }
    if (deploymentDb.previewResetBusy) {
      return problem(409, 'INVALID_STATE', 'A preview rollout or reset is running. Wait for it to finish, then reset the preview database.')
    }
    if (db.status !== 'available') {
      return problem(409, 'INVALID_STATE', "The preview database isn't available yet; wait for it, then reset it.")
    }
    db.resetRecommended = false
    const stored = previewEnvironments.get(a.project.id)
    if (stored) {
      stored.env.databaseDiverged = false
      stored.env.divergedMessage = null
    }
    return HttpResponse.json<Schemas['PreviewDatabaseResetDto']>(
      { jobId: nextId(), method: resetMethods[db.provider as DatabaseProvider] },
      { status: 202 },
    )
  }),

  http.post('*/api/projects/:id/deployments/:deploymentId/redeploy', async ({ request, params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    await record(request)
    const source = a.project.deployments?.find((d) => d.id === params.deploymentId)
    if (!source) {
      return notFound('The deployment was not found.')
    }
    if (!mayDeploy(a, source.target)) {
      return forbidden()
    }
    if (!configured(a.project)) {
      return problem(409, 'DEPLOYMENT_NOT_CONFIGURED', 'The project has no deployment settings.')
    }
    const created = seedDeployment(a.project, {
      target: source.target,
      gitRef: source.gitRef,
      gitSha: source.gitSha,
      releaseVersionId: source.releaseVersionId,
      releaseVersion: source.releaseVersion,
      releaseId: source.releaseId,
      status: 'queued',
      url: null,
      trigger: 'redeploy',
      triggeredBy: userRef(a.userId),
      createdAt: new Date().toISOString(),
    })
    return HttpResponse.json<Deployment>(created, { status: 202 })
  }),

  // FR-150: rollback per provider capability; `/promote` is its 0.2.0 alias.
  ...(['rollback', 'promote'] as const).map((action) =>
    http.post(`*/api/projects/:id/deployments/:deploymentId/${action}`, async ({ request, params }) => {
      const a = ownerMutation(request, params.id)
      if (a instanceof Response) {
        return a
      }
      await record(request)
      const source = a.project.deployments?.find((d) => d.id === params.deploymentId)
      if (!source) {
        return notFound('The deployment was not found.')
      }
      if (!configured(a.project)) {
        return problem(409, 'DEPLOYMENT_NOT_CONFIGURED', 'The project has no deployment settings.')
      }
      if (!canRollBackOn(source.platform)) {
        return problem(409, 'DEPLOYMENT_ACTION_UNSUPPORTED', 'The platform has no rollback.', { platform: source.platform })
      }
      if (source.target !== 'production' || source.status !== 'ready' || unknownAtPlatform.has(source.id)) {
        return problem(409, 'INVALID_DEPLOYMENT', 'Only a ready production deployment can be rolled back to.')
      }
      if (deploymentDb.down) {
        return problem(502, 'UPSTREAM_ERROR', 'The platform could not be reached.')
      }
      const trigger = rollbackTrigger(source.platform)
      const created = seedDeployment(a.project, {
        target: 'production',
        component: source.component,
        provider: source.provider,
        platform: source.platform,
        gitRef: source.gitRef,
        gitSha: source.gitSha,
        releaseVersionId: source.releaseVersionId,
        releaseVersion: source.releaseVersion,
        releaseId: source.releaseId,
        url: source.url,
        status: 'ready',
        trigger,
        kind: trigger,
        triggeredBy: userRef(a.userId),
        promotedFromDeploymentId: source.id,
        olderThanLatestMigration: source.olderThanLatestMigration,
        createdAt: new Date().toISOString(),
      })
      return HttpResponse.json<Deployment>(withRollbackState(a.project, created), { status: 202 })
    }),
  ),
]
