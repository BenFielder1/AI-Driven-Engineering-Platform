import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { describeError, validateJson } from '../../engine/schema-form/json-schema'
import { currentUser, nextId } from './auth'
import { allDefinitions } from './engine-run-control'
import { pipelinesDb, projectArtifactKey } from './pipeline-store'
import { problem } from './problem'
import { access, type Access } from './projects'

type Definition = Schemas['PipelineDefinitionDto']
type Version = Schemas['PipelineArtifactVersionDto']
type Granted = Exclude<Access, Response>

/**
 * FR-352's `fixture-cv` as a definition DTO (a test pipeline, not a pack): one stage reading the project-scope `master_cv`,
 * whose flat object schema gets the generated form (FR-362, FR-372).
 */
export const cvFixtureDefinition: Definition = {
  pipelineId: 'fixture-cv',
  title: 'Fixture CV',
  version: 1,
  hash: 'c0c1c2c3c4c5c6c7c8c9cacbcccdcecfd0d1d2d3d4d5d6d7d8d9dadbdcdddedf',
  packId: 'fixtures',
  start: ['tailor'],
  stages: [
    { id: 'tailor', title: 'Tailor', kind: 'agent', status: 'tailoring', agentKey: 'tailor', inputs: ['master_cv'], output: 'tailored', gate: null, transitions: [] },
  ],
  artifacts: [
    {
      key: 'master_cv',
      title: 'Master CV',
      format: 'json',
      scope: 'project',
      schema: {
        type: 'object',
        required: ['name', 'headline'],
        properties: {
          name: { type: 'string', title: 'Full name', minLength: 1 },
          headline: { type: 'string', title: 'Headline', minLength: 1, maxLength: 120 },
          years: { type: 'integer', title: 'Years of experience', minimum: 0 },
        },
      },
    },
    { key: 'tailored', title: 'Tailored', format: 'json', scope: 'run' },
  ],
  statuses: [
    { name: 'tailoring', generic: 'active' },
    { name: 'done', generic: 'completed' },
  ],
  runControl: 'engine',
  approvalModes: [],
  defaultApprovalMode: null,
  triggers: [{ kind: 'manual', input: null }],
}

/** A Markdown project-scope artifact (the text editor and text upload, FR-372). */
export const handbookFixtureDefinition: Definition = {
  ...cvFixtureDefinition,
  pipelineId: 'fixture-handbook',
  title: 'Fixture handbook',
  hash: 'd0d1d2d3d4d5d6d7d8d9dadbdcdddedfe0e1e2e3e4e5e6e7e8e9eaebecedeeef',
  stages: [
    { id: 'tailor', title: 'Tailor', kind: 'agent', status: 'tailoring', agentKey: 'tailor', inputs: ['handbook'], output: 'tailored', gate: null, transitions: [] },
  ],
  artifacts: [
    { key: 'handbook', title: 'Team handbook', format: 'markdown', scope: 'project' },
    { key: 'tailored', title: 'Tailored', format: 'json', scope: 'run' },
  ],
}

const forbidden = () => problem(403, 'FORBIDDEN', 'You do not have permission to do that.')
const notFound = () => problem(404, 'NOT_FOUND', 'The project artifact was not found.')

/** The artifact's definition entry, when the pipeline declares it with `scope: project`. */
function projectArtifact(pipelineId: unknown, key: unknown) {
  const def = allDefinitions().find((d) => d.pipelineId === pipelineId)
  return def?.artifacts.find((a) => a.key === key && a.scope === 'project')
}

const historyOf = (projectId: string, key: string) => {
  const id = projectArtifactKey(projectId, key)
  const versions = pipelinesDb.projectArtifacts.get(id) ?? []
  pipelinesDb.projectArtifacts.set(id, versions)
  return versions
}

const newestFirst = (versions: readonly Version[]) => [...versions].sort((a, b) => b.version - a.version)

/** Seeds a version of a project-scope artifact (oldest first; content as stored: JSON text or Markdown). */
export function seedProjectArtifactVersion(
  projectId: string,
  key: string,
  version: {
    status: Schemas['ArtifactStatus']
    content: string
    title?: string
    intact?: boolean
    createdBy?: Version['createdBy']
  },
): Version {
  const versions = historyOf(projectId, key)
  const n = versions.length + 1
  const stored: Version = {
    id: nextId(),
    key,
    title: version.title ?? key,
    version: n,
    parentVersion: n > 1 ? n - 1 : null,
    status: version.status,
    hash: `sha256:${nextId()}`,
    intact: version.intact ?? true,
    content: version.content,
    agentRunId: null,
    createdBy: version.createdBy ?? null,
    createdAt: new Date(Date.parse('2026-11-20T09:00:00Z') + n * 3_600_000).toISOString(),
    approvedAt: version.status === 'locked' ? new Date(Date.parse('2026-11-20T09:30:00Z') + n * 3_600_000).toISOString() : null,
  }
  versions.push(stored)
  return stored
}

/** Mirrors the API's access order: project access, then the role, then the artifact. */
function granted(id: unknown, level: 'viewer' | 'writer' | 'owner'): Granted | Response {
  const a = access(id)
  if (a instanceof Response) {
    return a
  }
  if (level === 'writer' && a.level === 'viewer') {
    return forbidden()
  }
  if (level === 'owner' && a.level !== 'owner' && a.level !== 'admin') {
    return forbidden()
  }
  return a
}

/** FR-352, FR-372, D-0.8.0-19: list (Viewer), add a version (Contributor), lock a draft (Owner). */
export const projectArtifactHandlers = [
  http.get('*/api/projects/:id/pipelines/:pipelineId/artifacts/:key', ({ params }) => {
    const a = granted(params.id, 'viewer')
    if (a instanceof Response) {
      return a
    }
    const artifact = projectArtifact(params.pipelineId, params.key)
    if (!artifact) {
      return notFound()
    }
    return HttpResponse.json<Version[]>(newestFirst(historyOf(a.project.id, artifact.key)))
  }),
  http.post('*/api/projects/:id/pipelines/:pipelineId/artifacts/:key/versions', async ({ request, params }) => {
    const body = (await request.json()) as Schemas['CreateProjectArtifactVersionRequest'] | null
    const content = body?.content
    if (content === undefined || content === null) {
      return problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors: { content: ['content is required.'] } })
    }
    const a = granted(params.id, 'writer')
    if (a instanceof Response) {
      return a
    }
    const artifact = projectArtifact(params.pipelineId, params.key)
    if (!artifact) {
      return notFound()
    }
    if (artifact.format === 'markdown' && typeof content !== 'string') {
      return problem(400, 'INPUT_INVALID', 'The input does not match its schema.', { details: [`${artifact.key}: must be text`] })
    }
    if (typeof artifact.schema === 'object' && artifact.schema !== null) {
      const errors = validateJson(artifact.schema, content)
      if (errors.length > 0) {
        return problem(400, 'INPUT_INVALID', 'The input does not match its schema.', {
          details: errors.map((e) => `${artifact.key}: ${describeError(e)}`),
        })
      }
    }
    // §4.10 for project scope: a new version supersedes open drafts (D-0.8.0-19).
    for (const v of historyOf(a.project.id, artifact.key)) {
      if (v.status === 'draft') {
        v.status = 'superseded'
      }
    }
    const created = seedProjectArtifactVersion(a.project.id, artifact.key, {
      status: 'draft',
      title: artifact.title,
      content: typeof content === 'string' ? content : JSON.stringify(content),
      createdBy: { id: a.userId, name: currentUser()?.name ?? 'Member' },
    })
    created.createdAt = new Date().toISOString()
    return HttpResponse.json<Version>(created, { status: 201 })
  }),
  http.post('*/api/projects/:id/pipelines/:pipelineId/artifacts/:key/versions/:version/lock', ({ params }) => {
    const a = granted(params.id, 'owner')
    if (a instanceof Response) {
      return a
    }
    const artifact = projectArtifact(params.pipelineId, params.key)
    if (!artifact) {
      return notFound()
    }
    const versions = historyOf(a.project.id, artifact.key)
    const target = versions.find((v) => v.version === Number(params.version))
    if (!target) {
      return notFound()
    }
    if (target.status !== 'draft') {
      return problem(409, 'ARTIFACT_NOT_DRAFT', 'The artifact version is not a draft.')
    }
    const newest = versions.filter((v) => v.status === 'locked').reduce((max, v) => Math.max(max, v.version), 0)
    if (target.version < newest) {
      return problem(409, 'CONFLICT', `Version ${String(newest)} is already locked; add a new version instead of locking version ${String(target.version)}.`)
    }
    target.status = 'locked'
    target.approvedAt = new Date().toISOString()
    return HttpResponse.json<Version>(target)
  }),
]
