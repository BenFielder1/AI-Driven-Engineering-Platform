/**
 * `?version=N` on the artifact stage pages (specification, planning) and artifact detail: a positive integer or absent.
 * FR-572: `&compare=M` on artifact detail opens the comparison of vM with vN (an activity receipt's "Changes").
 */
export interface ArtifactVersionSearch {
  version?: number
  compare?: number
}

const positive = (value: unknown) => {
  const n = typeof value === 'number' ? value : Number(value)
  return Number.isInteger(n) && n > 0 ? n : undefined
}

export function validateArtifactVersionSearch(search: Record<string, unknown>): ArtifactVersionSearch {
  const version = positive(search.version)
  const compare = positive(search.compare)
  return compare !== undefined && version !== undefined && compare !== version ? { version, compare } : { version }
}
