import { useQuery } from '@tanstack/react-query'
import { createContext, useContext } from 'react'

import { api } from '../../api/client'
import { unwrap } from '../api/hooks'

/**
 * FR-622: the names of the official packs' built-ins (`GET /api/packs/built-ins`), so a graph shows a stage bound to
 * one as a locked part. Same cache entry as the pack builder's list; it changes only with a release.
 */
export function useBuiltInNames(): ReadonlySet<string> {
  const builtIns = useQuery({
    queryKey: ['pack-built-ins'] as const,
    staleTime: Infinity,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/packs/built-ins', { signal })),
  })
  const data = builtIns.data
  return data ? new Set(data.map((b) => b.name)) : emptyNames
}

const emptyNames: ReadonlySet<string> = new Set()

/** The built-in names for the graph being drawn (provided by its body). */
export const BuiltInNamesContext = createContext<ReadonlySet<string>>(emptyNames)

export const useGraphBuiltIns = () => useContext(BuiltInNamesContext)
