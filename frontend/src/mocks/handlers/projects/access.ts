import type { Schemas } from '../../../api/client'
import { compareSemVer, normalizeVersion, parseSemVer } from '../../../features/versions/semver'
import { antiforgeryFailure, currentUser, unauthenticated } from '../auth'
import { githubDb } from '../github'
import { problem } from '../problem'
import { type Access, developmentVersionOf, makeReleaseVersion, roleOf } from './model'
import { projectsDb, type ReleaseVersion, type StoredProject } from './store'

/** FR-436: project access checks, request recording and the create and list helpers. */

/** Member (or Admin) access to a project; 401 signed out, 404 unknown or not a member (SPEC §2). */
export function access(id: unknown): Access {
  const user = currentUser()
  if (!user) {
    return unauthenticated()
  }
  const project = projectsDb.projects.find((p) => p.id === id)
  const role = project ? roleOf(project, user.id) : null
  if (!project || (!role && user.systemRole !== 'admin')) {
    return problem(404, 'NOT_FOUND', 'The project was not found.')
  }
  return { project, userId: user.id, level: role ?? 'admin' }
}

export const forbidden = () => problem(403, 'FORBIDDEN', 'Only project Owners can do that.')
export const isOwnerLevel = (a: Exclude<Access, Response>) => a.level === 'owner' || a.level === 'admin'

/** Access check for owner-only mutations, including antiforgery. */
export function ownerMutation(request: Request, id: unknown): Access {
  const a = access(id)
  if (a instanceof Response) {
    return a
  }
  const rejected = antiforgeryFailure(request)
  if (rejected) {
    return rejected
  }
  return isOwnerLevel(a) ? a : forbidden()
}

export async function record(request: Request): Promise<unknown> {
  const text = await request.clone().text()
  const body: unknown = text ? JSON.parse(text) : null
  projectsDb.requests.push({ method: request.method, path: new URL(request.url).pathname, body })
  return body
}

export const touch = (p: StoredProject) => {
  p.updatedAt = new Date().toISOString()
}

export function validation(errors: Record<string, string[]>) {
  return problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors })
}

/** FR-66: the initial version (default 0.1.0) is the first release version, in development. */
export function scratchVersions(body: Schemas['CreateProjectRequest']): ReleaseVersion[] | Response {
  const initialVersion = body.initialVersion ? normalizeVersion(body.initialVersion) : '0.1.0'
  if (!initialVersion) {
    return problem(400, 'VERSION_INVALID', `'${body.initialVersion ?? ''}' is not a valid version.`)
  }
  return [makeReleaseVersion({ version: initialVersion, request: body.idea })]
}

/**
 * FR-73 import (the API answers 501 until it is built; this follows the contract): the released tag must be in the
 * GitHub App repo's refs (TAG_NOT_FOUND) and a version (VERSION_INVALID); the version to develop must be valid and
 * greater (VERSION_NOT_GREATER). Creates an `imported` row for the released tag plus the version `in_development`.
 */
export function importVersions(
  body: Schemas['CreateProjectRequest'],
  hostRefs?: Schemas['GitLabRepoRefsDto'] | Schemas['BitbucketRepoRefsDto'],
): ReleaseVersion[] | Response {
  const releasedTag = body.import?.releasedTag ?? null
  let released: string | null = null
  if (releasedTag !== null) {
    const refs = hostRefs ?? (body.git.repoFullName ? githubDb.refs[body.git.repoFullName] : undefined)
    const tag = refs?.tags.find((t) => t.name === releasedTag)
    const asRelease = refs && 'releases' in refs ? refs.releases.some((r) => r.tagName === releasedTag) : false
    if (refs && !tag && !asRelease) {
      return problem(400, 'TAG_NOT_FOUND', `The tag '${releasedTag}' was not found in the repository.`)
    }
    released = normalizeVersion(tag ? tag.semver : releasedTag)
    if (!released) {
      return problem(400, 'VERSION_INVALID', `The tag '${releasedTag}' is not a semantic version.`)
    }
  }
  const text = body.import?.developmentVersion ?? ''
  const development = normalizeVersion(text)
  if (!development) {
    return problem(400, 'VERSION_INVALID', `'${text}' is not a valid version.`)
  }
  const [dev, base] = [parseSemVer(development), released ? parseSemVer(released) : null]
  if (dev && base && compareSemVer(dev, base) <= 0) {
    return problem(409, 'VERSION_NOT_GREATER', `${development} is not greater than the released version ${released ?? ''}.`)
  }
  const baseCommitSha = 'c0ffee1234567890c0ffee1234567890c0ffee12'
  return [
    ...(released
      ? [makeReleaseVersion({ version: released, status: 'imported', tag: releasedTag, mergeCommitSha: baseCommitSha, request: '' })]
      : []),
    makeReleaseVersion({ version: development, request: body.idea, baseTag: releasedTag, baseCommitSha }),
  ]
}

/**
 * GET /projects and /projects/kpis: the caller's projects (all for Admins) matching search, phase, status, pack and dev
 * version. FR-440: SDLC projects by default, engine projects only with kind=engine, app projects never.
 */
export function listFiltered(user: { id: string; systemRole: string }, q: URLSearchParams) {
  const search = q.get('search')?.toLowerCase()
  const phase = q.get('phase')
  const status = q.get('status')
  const hasDevelopment = q.get('hasDevelopmentVersion')
  const pack = q.get('pack')
  const kind = q.get('kind') === 'engine' ? 'engine' : q.get('kind') === 'app' ? null : 'sdlc'
  return projectsDb.projects
    .filter((p) => kind !== null && p.kind === kind)
    .filter((p) => user.systemRole === 'admin' || roleOf(p, user.id))
    .filter((p) => !search || p.name.toLowerCase().includes(search))
    .filter((p) => !phase || p.currentPhase === phase)
    .filter((p) => !status || p.status === status)
    .filter((p) => !pack || p.stackPacks.includes(pack))
    .filter((p) => hasDevelopment === null || (developmentVersionOf(p) !== undefined) === (hasDevelopment === 'true'))
}
