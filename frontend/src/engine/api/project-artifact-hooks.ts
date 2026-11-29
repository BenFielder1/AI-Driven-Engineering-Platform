import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api } from '../../api/client'
import { unwrap } from './hooks'
import { engineKeys } from './keys'
import type { ProjectArtifactVersion } from './types'

/**
 * Where a project-scope artifact lives: its key, and one pipeline declaring it (the routes go through a pipeline, but
 * the history is per project and key, D-0.8.0-19, so any declaring pipeline reads the same versions).
 */
export interface ProjectArtifactRef {
  projectId: string
  pipelineId: string
  key: string
}

const path = ({ projectId, pipelineId, key }: ProjectArtifactRef) => ({ id: projectId, pipelineId, key })

/** FR-352, FR-372: every version of a project-scope artifact, newest first (Viewer and up). */
export function useProjectArtifactVersions({ projectId, pipelineId, key }: ProjectArtifactRef) {
  return useQuery({
    queryKey: engineKeys.projectArtifactVersions(projectId, key, pipelineId),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/projects/{id}/pipelines/{pipelineId}/artifacts/{key}', {
          params: { path: { id: projectId, pipelineId, key } },
          signal,
        }),
      ),
  })
}

/** Puts a returned version into the cached list (replacing the same version), then refetches the list. */
function useMergeVersion(ref: ProjectArtifactRef) {
  const queryClient = useQueryClient()
  const listKey = engineKeys.projectArtifactVersions(ref.projectId, ref.key, ref.pipelineId)
  return {
    merge: (version: ProjectArtifactVersion) => {
      queryClient.setQueryData<ProjectArtifactVersion[]>(listKey, (versions) =>
        versions ? [version, ...versions.filter((v) => v.version !== version.version)].sort((a, b) => b.version - a.version) : versions,
      )
    },
    // Every read of the key's history (it is shared by the pipelines declaring it).
    refetch: () => queryClient.invalidateQueries({ queryKey: engineKeys.projectArtifact(ref.projectId, ref.key) }),
  }
}

/**
 * FR-352, FR-372: add the next version (Contributor): a string for a Markdown artifact, the JSON value for a JSON one.
 * It is a draft (it supersedes open drafts) unless the artifact auto-locks. Errors: 400 VALIDATION (no content) or
 * INPUT_INVALID (details: the failing paths), 403 FORBIDDEN, 404 NOT_FOUND.
 */
export function useAddProjectArtifactVersion(ref: ProjectArtifactRef) {
  const cache = useMergeVersion(ref)
  return useMutation({
    mutationFn: async (content: unknown) =>
      unwrap(
        await api.POST('/api/projects/{id}/pipelines/{pipelineId}/artifacts/{key}/versions', {
          params: { path: path(ref) },
          body: { content },
        }),
      ),
    onSuccess: cache.merge,
    onSettled: cache.refetch,
  })
}

/**
 * FR-352, FR-372: lock a draft version (Owner); runs started from now on pin it. Errors: 403 FORBIDDEN, 404 NOT_FOUND,
 * 409 ARTIFACT_NOT_DRAFT (no longer a draft) or CONFLICT (a newer version is already locked, D-0.8.0-19).
 */
export function useLockProjectArtifactVersion(ref: ProjectArtifactRef) {
  const cache = useMergeVersion(ref)
  return useMutation({
    mutationFn: async (version: number) =>
      unwrap(
        await api.POST('/api/projects/{id}/pipelines/{pipelineId}/artifacts/{key}/versions/{version}/lock', {
          params: { path: { ...path(ref), version } },
        }),
      ),
    onSuccess: cache.merge,
    onSettled: cache.refetch,
  })
}
