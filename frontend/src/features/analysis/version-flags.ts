import { useQuery } from '@tanstack/react-query'

import { releaseVersionsQueryOptions, type ReleaseVersion } from '../versions/versions-api'

export interface VersionAnalysisFlags {
  /** FR-182, FR-644: the version starts from existing code (a base commit) or agrees its stack there, so the Analysis page is in the project nav. */
  hasPage: boolean
  /** FR-178, FR-641, §4.27: the version's stack is inferred or recommended, so the lifecycle tracker shows Analysis. */
  hasStage: boolean
}

/** What a release version means for the Analysis page and the lifecycle tracker. */
export function versionAnalysisFlags(version: Pick<ReleaseVersion, 'baseCommitSha' | 'stackSource'> | undefined): VersionAnalysisFlags {
  const hasStage = version?.stackSource === 'infer' || version?.stackSource === 'recommend'
  return { hasPage: hasStage || Boolean(version?.baseCommitSha), hasStage }
}

/** The flags of the project's current release version (GET /versions, shared cache with the version switcher). */
export function useCurrentVersionFlags(projectId: string | undefined, releaseVersionId: string | null | undefined): VersionAnalysisFlags {
  const versions = useQuery({ ...releaseVersionsQueryOptions(projectId ?? ''), enabled: projectId !== undefined && Boolean(releaseVersionId) })
  return versionAnalysisFlags(versions.data?.find((v) => v.id === releaseVersionId))
}
