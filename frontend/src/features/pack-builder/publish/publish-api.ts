import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../../api/client'
import { unwrap } from '../../../engine/api/hooks'
import { toApiError } from '../../../lib/errors'
import { marketplaceKeys } from '../../marketplace/marketplace-api'
import { projectKeys } from '../../projects/projects-api'
import { packKeys } from '../pack-api'

export type PackVersion = Schemas['PackVersionDto']
export type PackListing = Schemas['PackListingDto']
export type PackInvite = Schemas['PackInviteDto']
export type PublishRequest = Schemas['PublishPackVersionRequest']
export type UpdateListingRequest = Schemas['UpdatePackListingRequest']
/** FR-488: an app with a grant, as the pack's Owners see it (no client id, run id, input, subject or secret value). */
export type PackAccessApp = Schemas['PackAccessAppDto']

export const publishKeys = {
  all: (projectId: string) => [...packKeys.all(projectId), 'publish'] as const,
  versions: (projectId: string) => [...publishKeys.all(projectId), 'versions'] as const,
  listing: (projectId: string) => [...publishKeys.all(projectId), 'listing'] as const,
  invites: (projectId: string) => [...publishKeys.all(projectId), 'invites'] as const,
  access: (projectId: string) => [...publishKeys.all(projectId), 'access'] as const,
}

const path = (id: string) => ({ params: { path: { id } } })

/** After a publish, withdraw or listing change: the Publish page and the marketplace show the new state. */
function useRefreshPublishing(projectId: string) {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: publishKeys.all(projectId) }),
      queryClient.invalidateQueries({ queryKey: marketplaceKeys.all }),
    ])
}

/** FR-479: the pack's published and withdrawn versions, newest first (Viewer and up). */
export function usePackVersions(projectId: string) {
  return useQuery({
    queryKey: publishKeys.versions(projectId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/engine-projects/{id}/pack/versions', { ...path(projectId), signal })),
  })
}

/** FR-480: the pack's listing (`exists: false` before the first publish or edit) and what it shows (Viewer and up). */
export function usePackListing(projectId: string, enabled = true) {
  return useQuery({
    enabled,
    queryKey: publishKeys.listing(projectId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/engine-projects/{id}/pack/listing', { ...path(projectId), signal })),
  })
}

/** FR-482: the invited addresses. Only Owners may read them (`enabled` is false for anyone else). */
export function usePackInvites(projectId: string, enabled: boolean) {
  return useQuery({
    queryKey: publishKeys.invites(projectId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/engine-projects/{id}/pack/invites', { ...path(projectId), signal })),
    enabled,
  })
}

/** FR-479: publish the current draft as `version` with notes; the first publish sets the slug (Owner). */
export function usePublishVersion(projectId: string) {
  const refresh = useRefreshPublishing(projectId)
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: PublishRequest) => unwrap(await api.POST('/api/engine-projects/{id}/pack/versions', { ...path(projectId), body })),
    onSuccess: async () => {
      await refresh()
      // The project's pack gets its slug on the first publish.
      await queryClient.invalidateQueries({ queryKey: projectKeys.detail(projectId), exact: true })
    },
  })
}

/** FR-481: withdraw one version: new runs of it are refused; active runs finish (Owner). */
export function useWithdrawVersion(projectId: string) {
  const refresh = useRefreshPublishing(projectId)
  return useMutation({
    mutationFn: async (version: string) =>
      unwrap(await api.POST('/api/engine-projects/{id}/pack/versions/{version}/withdraw', { params: { path: { id: projectId, version } } })),
    onSuccess: refresh,
  })
}

/** FR-481: withdraw the whole pack, or restore it (it comes back unlisted; apps must request access again) (Owner). */
export function useSetPackWithdrawn(projectId: string) {
  const refresh = useRefreshPublishing(projectId)
  return useMutation({
    mutationFn: async (action: 'withdraw' | 'restore') =>
      unwrap(
        action === 'withdraw'
          ? await api.POST('/api/engine-projects/{id}/pack/withdraw', path(projectId))
          : await api.POST('/api/engine-projects/{id}/pack/restore', path(projectId)),
      ),
    onSuccess: refresh,
  })
}

/** FR-480: save the listing (Owner); `version` guards the write (409 CONFLICT when stale). */
export function useUpdateListing(projectId: string) {
  const refresh = useRefreshPublishing(projectId)
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: UpdateListingRequest) => unwrap(await api.PUT('/api/engine-projects/{id}/pack/listing', { ...path(projectId), body })),
    onSuccess: async (listing) => {
      queryClient.setQueryData(publishKeys.listing(projectId), listing)
      await refresh()
    },
  })
}

/** FR-482: invite addresses (1–200 a request; those already invited are skipped). Answers the whole list (Owner). */
export function useAddInvites(projectId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (emails: string[]) => unwrap(await api.POST('/api/engine-projects/{id}/pack/invites', { ...path(projectId), body: { emails } })),
    onSuccess: (invites) => {
      queryClient.setQueryData(publishKeys.invites(projectId), invites)
    },
  })
}

/** FR-482: remove an invited address; that account's apps lose access at once (Owner). */
export function useRemoveInvite(projectId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (email: string) => {
      const result = await api.DELETE('/api/engine-projects/{id}/pack/invites/{email}', { params: { path: { id: projectId, email } } })
      if (!result.response.ok) {
        throw toApiError(result.error, result.response)
      }
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: publishKeys.invites(projectId) }),
  })
}

/** FR-488: the apps with a grant for the pack in any state, with 30-day run counts per version. Owners only. */
export function usePackAccessApps(projectId: string, enabled: boolean) {
  return useQuery({
    queryKey: publishKeys.access(projectId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/engine-projects/{id}/pack/access', { ...path(projectId), signal })),
    enabled,
  })
}

/**
 * FR-487, §4.109: block an app (its active grant ends and its requests are refused) or unblock it (the grant becomes
 * removed: the app must request access again). Owner.
 */
export function useSetAppBlocked(projectId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ appId, action }: { appId: string; action: 'block' | 'unblock' }) =>
      unwrap(
        action === 'block'
          ? await api.POST('/api/engine-projects/{id}/pack/access/{appId}/block', { params: { path: { id: projectId, appId } } })
          : await api.POST('/api/engine-projects/{id}/pack/access/{appId}/unblock', { params: { path: { id: projectId, appId } } }),
      ),
    onSuccess: (changed) => {
      queryClient.setQueryData<PackAccessApp[]>(publishKeys.access(projectId), (apps) => apps?.map((a) => (a.appId === changed.appId ? changed : a)))
    },
  })
}
