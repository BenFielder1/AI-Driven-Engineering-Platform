import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { unwrap } from '../../engine/api/hooks'
import { engineKeys } from '../../engine/api/keys'
import { toApiError } from '../../lib/errors'
import { projectKeys } from '../projects/projects-api'

export type UserPack = Schemas['UserPackDto']
export type PackAgent = Schemas['PackAgentDto']
export type PackTemplate = Schemas['PackArtifactTemplateDto']
export type PackFlow = Schemas['PackFlowDto']
export type PackPipeline = Schemas['UserPackPipelineDto']
export type PackTool = Schemas['PackToolDto']
export type PackRule = Schemas['PackRuleDto']
export type RuleType = Schemas['UserPackRuleType']
export type ToolTier = Schemas['ToolTier']
export type PackComponentRef = Schemas['PackComponentRefDto']
export type PackImportProblem = Schemas['PackImportProblemDto']
export type PackImportResult = Schemas['PackImportResultDto']
export type FlowKind = Schemas['UserPackFlowKind']
export type TemplateFormat = Schemas['UserPackArtifactFormat']

/** The component kinds the builder edits (FR-453, FR-454, FR-455, FR-458, FR-459, FR-513), as the API's route segments. */
export type ComponentKind = 'agents' | 'artifacts' | 'tools' | 'rules' | 'flows' | 'pipelines'

interface KindTypes {
  agents: { dto: PackAgent; create: Schemas['CreatePackAgentRequest']; update: Schemas['UpdatePackAgentRequest'] }
  artifacts: { dto: PackTemplate; create: Schemas['CreatePackArtifactTemplateRequest']; update: Schemas['UpdatePackArtifactTemplateRequest'] }
  tools: { dto: PackTool; create: Schemas['CreatePackToolRequest']; update: Schemas['UpdatePackToolRequest'] }
  rules: { dto: PackRule; create: Schemas['CreatePackRuleRequest']; update: Schemas['UpdatePackRuleRequest'] }
  flows: { dto: PackFlow; create: Schemas['CreatePackFlowRequest']; update: Schemas['UpdatePackFlowRequest'] }
  pipelines: { dto: PackPipeline; create: Schemas['CreatePackPipelineRequest']; update: Schemas['UpdatePackPipelineRequest'] }
}
export type ComponentDto<K extends ComponentKind> = KindTypes[K]['dto']
export type CreateBody<K extends ComponentKind> = KindTypes[K]['create']
export type UpdateBody<K extends ComponentKind> = KindTypes[K]['update']

export const packKeys = {
  all: (projectId: string) => ['user-pack', projectId] as const,
  pack: (projectId: string) => [...packKeys.all(projectId), 'pack'] as const,
  /** FR-626: the Pack page summary (`GET …/pack/summary`). */
  summary: (projectId: string) => [...packKeys.all(projectId), 'summary'] as const,
  list: (projectId: string, kind: ComponentKind) => [...packKeys.all(projectId), kind] as const,
  one: (projectId: string, kind: ComponentKind, key: string) => [...packKeys.list(projectId, kind), key] as const,
}

const path = (id: string) => ({ params: { path: { id } } })
const pathKey = (id: string, key: string) => ({ params: { path: { id, key } } })

/** A 204 response, or its problem as an `ApiError`. */
function noContent(result: { error?: unknown; response: Response }): void {
  if (result.error !== undefined) {
    throw toApiError(result.error, result.response)
  }
}

/** One typed call per kind and verb: the generated client needs literal paths (CLAUDE.md rule 2). */
const calls = {
  list: {
    agents: async (id: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/agents', path(id))),
    artifacts: async (id: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/artifacts', path(id))),
    tools: async (id: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/tools', path(id))),
    rules: async (id: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/rules', path(id))),
    flows: async (id: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/flows', path(id))),
    pipelines: async (id: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/pipelines', path(id))),
  },
  get: {
    agents: async (id: string, key: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/agents/{key}', pathKey(id, key))),
    artifacts: async (id: string, key: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/artifacts/{key}', pathKey(id, key))),
    tools: async (id: string, key: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/tools/{key}', pathKey(id, key))),
    rules: async (id: string, key: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/rules/{key}', pathKey(id, key))),
    flows: async (id: string, key: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/flows/{key}', pathKey(id, key))),
    pipelines: async (id: string, key: string) => unwrap(await api.GET('/api/engine-projects/{id}/pack/pipelines/{key}', pathKey(id, key))),
  },
  create: {
    agents: async (id: string, body: CreateBody<'agents'>) => unwrap(await api.POST('/api/engine-projects/{id}/pack/agents', { ...path(id), body })),
    artifacts: async (id: string, body: CreateBody<'artifacts'>) =>
      unwrap(await api.POST('/api/engine-projects/{id}/pack/artifacts', { ...path(id), body })),
    tools: async (id: string, body: CreateBody<'tools'>) => unwrap(await api.POST('/api/engine-projects/{id}/pack/tools', { ...path(id), body })),
    rules: async (id: string, body: CreateBody<'rules'>) => unwrap(await api.POST('/api/engine-projects/{id}/pack/rules', { ...path(id), body })),
    flows: async (id: string, body: CreateBody<'flows'>) => unwrap(await api.POST('/api/engine-projects/{id}/pack/flows', { ...path(id), body })),
    pipelines: async (id: string, body: CreateBody<'pipelines'>) =>
      unwrap(await api.POST('/api/engine-projects/{id}/pack/pipelines', { ...path(id), body })),
  },
  update: {
    agents: async (id: string, key: string, body: UpdateBody<'agents'>) =>
      unwrap(await api.PUT('/api/engine-projects/{id}/pack/agents/{key}', { ...pathKey(id, key), body })),
    artifacts: async (id: string, key: string, body: UpdateBody<'artifacts'>) =>
      unwrap(await api.PUT('/api/engine-projects/{id}/pack/artifacts/{key}', { ...pathKey(id, key), body })),
    tools: async (id: string, key: string, body: UpdateBody<'tools'>) =>
      unwrap(await api.PUT('/api/engine-projects/{id}/pack/tools/{key}', { ...pathKey(id, key), body })),
    rules: async (id: string, key: string, body: UpdateBody<'rules'>) =>
      unwrap(await api.PUT('/api/engine-projects/{id}/pack/rules/{key}', { ...pathKey(id, key), body })),
    flows: async (id: string, key: string, body: UpdateBody<'flows'>) =>
      unwrap(await api.PUT('/api/engine-projects/{id}/pack/flows/{key}', { ...pathKey(id, key), body })),
    pipelines: async (id: string, key: string, body: UpdateBody<'pipelines'>) =>
      unwrap(await api.PUT('/api/engine-projects/{id}/pack/pipelines/{key}', { ...pathKey(id, key), body })),
  },
  remove: {
    agents: async (id: string, key: string, version: number) => {
      noContent(await api.DELETE('/api/engine-projects/{id}/pack/agents/{key}', { params: { path: { id, key }, query: { version } } }))
    },
    artifacts: async (id: string, key: string, version: number) => {
      noContent(await api.DELETE('/api/engine-projects/{id}/pack/artifacts/{key}', { params: { path: { id, key }, query: { version } } }))
    },
    tools: async (id: string, key: string, version: number) => {
      noContent(await api.DELETE('/api/engine-projects/{id}/pack/tools/{key}', { params: { path: { id, key }, query: { version } } }))
    },
    rules: async (id: string, key: string, version: number) => {
      noContent(await api.DELETE('/api/engine-projects/{id}/pack/rules/{key}', { params: { path: { id, key }, query: { version } } }))
    },
    flows: async (id: string, key: string, version: number) => {
      noContent(await api.DELETE('/api/engine-projects/{id}/pack/flows/{key}', { params: { path: { id, key }, query: { version } } }))
    },
    pipelines: async (id: string, key: string, version: number) => {
      noContent(await api.DELETE('/api/engine-projects/{id}/pack/pipelines/{key}', { params: { path: { id, key }, query: { version } } }))
    },
  },
}

/** FR-461: one pipeline save as a plain call (autosave sends from outside a component, e.g. after the editor closed). */
export const updatePackPipeline = (projectId: string, key: string, body: UpdateBody<'pipelines'>) => calls.update.pipelines(projectId, key, body)

/** FR-452, FR-467: the project's own user pack, with its component counts. */
export function useUserPack(projectId: string) {
  return useQuery({
    queryKey: packKeys.pack(projectId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/engine-projects/{id}/pack', { ...path(projectId), signal })),
  })
}

/** The pack's components of one kind, in key order. */
export function usePackComponents<K extends ComponentKind>(projectId: string, kind: K, { enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    enabled,
    queryKey: packKeys.list(projectId, kind),
    queryFn: () => calls.list[kind](projectId) as Promise<ComponentDto<K>[]>,
  })
}

/** One component by key (404 NOT_FOUND when the pack has none). */
export function usePackComponent<K extends ComponentKind>(projectId: string, kind: K, key: string) {
  return useQuery({
    queryKey: packKeys.one(projectId, kind, key),
    queryFn: () => calls.get[kind](projectId, key) as Promise<ComponentDto<K>>,
  })
}

/**
 * Any change to the pack makes its counts, lists, Pack page summary (FR-626) and (FR-466) the draft pipelines Start run
 * offers stale, and so is the project itself: FR-624's first save points it at its new copy. Used after this tab's own
 * saves and on the hub's `packUpdated` (D-1.1.0-43). Runs already started keep their pinned version.
 */
export function invalidatePackQueries(queryClient: QueryClient, projectId: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: packKeys.all(projectId) }),
    // Only this project's drafts: the registry's pipelines don't change with a project's pack, and FR-624's switch
    // between the registry and the copy follows from the project refetch below.
    queryClient.invalidateQueries({ queryKey: engineKeys.projectPipelines(projectId) }),
    queryClient.invalidateQueries({ queryKey: projectKeys.detail(projectId), exact: true }),
  ])
}

/** {@link invalidatePackQueries} for the project, as a mutation's `onSuccess`. */
export function useRefreshPack(projectId: string) {
  const queryClient = useQueryClient()
  return () => invalidatePackQueries(queryClient, projectId)
}

export function useCreateComponent<K extends ComponentKind>(projectId: string, kind: K) {
  const refresh = useRefreshPack(projectId)
  return useMutation({
    mutationFn: (body: CreateBody<K>) =>
      (calls.create[kind] as (id: string, body: CreateBody<K>) => Promise<ComponentDto<K>>)(projectId, body),
    onSuccess: refresh,
  })
}

/** Saves with the loaded `version`; a stale one is 409 CONFLICT (FR-452), which the editor offers to reload. */
export function useUpdateComponent<K extends ComponentKind>(projectId: string, kind: K, key: string) {
  const queryClient = useQueryClient()
  const refresh = useRefreshPack(projectId)
  return useMutation({
    mutationFn: (body: UpdateBody<K>) =>
      (calls.update[kind] as (id: string, key: string, body: UpdateBody<K>) => Promise<ComponentDto<K>>)(projectId, key, body),
    onSuccess: (saved) => {
      queryClient.setQueryData(packKeys.one(projectId, kind, key), saved)
      return refresh()
    },
  })
}

export function useDeleteComponent(projectId: string, kind: ComponentKind, key: string) {
  const queryClient = useQueryClient()
  const refresh = useRefreshPack(projectId)
  return useMutation({
    mutationFn: (version: number) => calls.remove[kind](projectId, key, version),
    onSuccess: () => {
      queryClient.removeQueries({ queryKey: packKeys.one(projectId, kind, key) })
      return refresh()
    },
  })
}

/** What an import came to (FR-462): applied, refused with every problem, or waiting for the replacements to be confirmed. */
export type ImportOutcome =
  | { kind: 'imported'; result: PackImportResult }
  | { kind: 'problems'; problems: PackImportProblem[] }
  | { kind: 'confirm'; replaces: PackComponentRef[] }

/**
 * FR-462: `POST …/pack/import` with one `.zip` or single pack files. 400 IMPORT_INVALID and the 409 CONFLICT asking to
 * confirm replacements are outcomes, not failures; any other error (LIMIT_EXCEEDED, FORBIDDEN…) throws.
 */
export async function importPackFiles(projectId: string, files: readonly File[], confirm: boolean): Promise<ImportOutcome> {
  const form = new FormData()
  for (const file of files) {
    form.append('files', file, file.name)
  }
  const result = await api.POST('/api/engine-projects/{id}/pack/import', {
    params: { path: { id: projectId }, query: confirm ? { confirm: true } : {} },
    // The typed body is a placeholder: the request is the multipart form built above.
    body: { files: [] },
    bodySerializer: () => form,
  })
  if (result.data !== undefined) {
    return { kind: 'imported', result: result.data }
  }
  const problem = result.error as Partial<Schemas['PackImportProblemDetailsDto']> | undefined
  if (problem?.errorCode === 'IMPORT_INVALID' && problem.problems) {
    return { kind: 'problems', problems: problem.problems }
  }
  if (problem?.errorCode === 'CONFLICT' && problem.reason === 'confirm_replace' && problem.replaces) {
    return { kind: 'confirm', replaces: problem.replaces }
  }
  throw toApiError(result.error, result.response)
}

/** FR-462: import into the project's pack; an applied import refreshes the pack, its lists and the draft pipelines. */
export function useImportPack(projectId: string) {
  const refresh = useRefreshPack(projectId)
  return useMutation({
    mutationFn: ({ files, confirm }: { files: readonly File[]; confirm: boolean }) => importPackFiles(projectId, files, confirm),
    onSuccess: (outcome) => (outcome.kind === 'imported' ? refresh() : undefined),
  })
}

/** The file name of a download: the response's `Content-Disposition` name, or the fallback. */
export function downloadName(header: string | null, fallback: string): string {
  const match = header ? /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(header) : null
  return match?.[1] ? decodeURIComponent(match[1]) : fallback
}

/** FR-462: `GET …/pack/export`, the pack as a `.zip` (no secret values), saved through the browser. */
export function useExportPack(projectId: string) {
  return useMutation({
    mutationFn: async (fallbackName: string) => {
      const result = await api.GET('/api/engine-projects/{id}/pack/export', { ...path(projectId), parseAs: 'blob' })
      if (result.error !== undefined) {
        throw toApiError(result.error, result.response)
      }
      const name = downloadName(result.response.headers.get('Content-Disposition'), fallbackName)
      const url = URL.createObjectURL(result.data)
      const link = document.createElement('a')
      link.href = url
      link.download = name
      document.body.append(link)
      link.click()
      link.remove()
      URL.revokeObjectURL(url)
      return name
    },
  })
}
