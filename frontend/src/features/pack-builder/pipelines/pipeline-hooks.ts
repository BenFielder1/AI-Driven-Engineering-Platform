import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState } from 'react'

import { api, type Schemas } from '../../../api/client'
import { writeCanvasDocument, type CanvasDocument } from '../../../engine/canvas/editor/canvas-document'
import type { CanvasCatalog } from '../../../engine/canvas/editor/palette'
import { unwrap } from '../../../engine/api/hooks'
import { errorMessage, isStaleWrite } from '../../../lib/errors'
import { engineRoutes } from '../../engine-projects/project/engine-project-access'
import { settingsOf } from '../flows/flow-model'
import { packKeys, updatePackPipeline, usePackComponents, useRefreshPack, type PackPipeline } from '../pack-api'
import { withPackAgents } from '../../../engine/components/agent-roles'

/** How long the editor waits after the last change before it saves (FR-461 autosave) and validates (FR-460). */
export const AUTOSAVE_MS = 800
export const VALIDATE_MS = 400

/** `value`, once it has stopped changing (as JSON) for `ms`. */
export function useDebounced<T>(value: T, ms: number): T {
  const [settled, setSettled] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => {
      setSettled((current) => (JSON.stringify(current) === JSON.stringify(value) ? current : value))
    }, ms)
    return () => {
      clearTimeout(timer)
    }
  }, [value, ms])
  return settled
}

export type ValidateBody = Schemas['ValidatePackPipelineRequest']

/**
 * FR-460: the diagnostics of a pipeline (`POST …/pipelines/{key}/validate`, Viewer and up) for `body`: an unsaved canvas
 * document or YAML text, or the saved pipeline when `body` is null. Debounced, and the previous list stays shown while
 * the next check runs.
 */
export function usePipelineDiagnostics(projectId: string, key: string, body: ValidateBody | null) {
  const settled = useDebounced(body, VALIDATE_MS)
  return useQuery({
    queryKey: [...packKeys.one(projectId, 'pipelines', key), 'validate', settled],
    queryFn: async ({ signal }) =>
      unwrap(
        await api.POST('/api/engine-projects/{id}/pack/pipelines/{key}/validate', {
          params: { path: { id: projectId, key } },
          body: settled,
          signal,
        }),
      ),
    placeholderData: keepPreviousData,
    staleTime: 30_000,
  })
}

/** The diagnostics' state for the editor's Problems list. */
export const diagnosticsState = (q: ReturnType<typeof usePipelineDiagnostics>) =>
  q.isError ? ('failed' as const) : q.isFetching || q.isPending ? ('checking' as const) : ('checked' as const)

/** FR-461: what the palette and inspector offer: the pack's agents (FR-569: with their role cards), flows (with a debate's sides), templates and rules. */
export function useCanvasCatalog(projectId: string): CanvasCatalog {
  const agents = usePackComponents(projectId, 'agents')
  const artifacts = usePackComponents(projectId, 'artifacts')
  const flows = usePackComponents(projectId, 'flows')
  const rules = usePackComponents(projectId, 'rules')
  const tools = usePackComponents(projectId, 'tools')
  // FR-569: each agent's role card for the inspector (the canvas being edited shows its own inputs and output).
  const roles = withPackAgents([], agents.data ?? [], tools.data ?? [])
  return {
    agents: (agents.data ?? []).map((a) => ({ key: a.key, title: a.title, role: roles.find((r) => r.key === a.key) })),
    // FR-618: with its format (a Render node offers only Markdown and text artefacts as its output).
    artifacts: (artifacts.data ?? []).map((t) => ({ key: t.key, title: t.title, format: t.format })),
    flows: (flows.data ?? []).map((f) => ({
      key: f.key,
      title: f.title,
      kind: f.kind,
      branches: f.kind === 'debate' ? settingsOf(f.kind, f.config).branches.map((b) => b.name).filter(Boolean) : [],
    })),
    // FR-513, FR-515, FR-516, FR-618: every rule, by type (the inspector offers check rules for validation, requirements
    // and veto, and compute, fetch and render rules for Compute, Data source and Render nodes), each linked to its page.
    rules: (rules.data ?? []).map((r) => ({ key: r.key, title: r.title, type: r.type, link: { to: engineRoutes.rule, params: { id: projectId, key: r.key } } })),
  }
}

export type SaveState = { kind: 'saved' } | { kind: 'pending' } | { kind: 'saving' } | { kind: 'conflict' } | { kind: 'failed'; message: string }

/**
 * FR-461 autosave: each change is saved `AUTOSAVE_MS` after the last one with the version token of the last save
 * (FR-452). One save at a time; changes made meanwhile follow it with the version it returns. A stale token (409
 * CONFLICT) stops saving until the user reloads; their document stays on the canvas. When the editor closes, what is
 * still waiting is sent, after the save in flight if there is one.
 */
export function useCanvasAutosave(projectId: string, pipeline: PackPipeline, enabled: boolean) {
  const queryClient = useQueryClient()
  const refresh = useRefreshPack(projectId)
  // `useRefreshPack` is a new function each render; `send` (and the unmount effect) must stay stable.
  const refreshRef = useRef(refresh)
  const version = useRef(pipeline.version)
  const pending = useRef<{ doc: CanvasDocument; title: string } | null>(null)
  const inFlight = useRef<Promise<void> | null>(null)
  const stopped = useRef(false)
  const mounted = useRef(true)
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null)
  const [state, setState] = useState<SaveState>({ kind: 'saved' })
  // The save that follows a save (changes made while it ran) goes through the latest `flush`.
  const again = useRef<() => void>(() => undefined)
  const key = pipeline.key

  /** Sends one document with the current version; true when it was saved. Safe after unmount (no state is set). */
  const send = useCallback(
    async (next: { doc: CanvasDocument; title: string }): Promise<boolean> => {
      try {
        const saved = await updatePackPipeline(projectId, key, {
          title: next.title.trim(),
          mode: 'canvas',
          yaml: null,
          canvas: writeCanvasDocument(next.doc),
          version: version.current,
        })
        version.current = saved.version
        queryClient.setQueryData(packKeys.one(projectId, 'pipelines', key), saved)
        void refreshRef.current()
        return true
      } catch (error) {
        pending.current ??= next
        if (isStaleWrite(error)) {
          stopped.current = true
        }
        if (mounted.current) {
          setState(isStaleWrite(error) ? { kind: 'conflict' } : { kind: 'failed', message: errorMessage(error) })
        }
        return false
      }
    },
    [projectId, key, queryClient],
  )

  const flush = useCallback(() => {
    if (timer.current) {
      clearTimeout(timer.current)
      timer.current = null
    }
    const next = pending.current
    if (!next || inFlight.current || stopped.current) {
      return
    }
    pending.current = null
    setState({ kind: 'saving' })
    inFlight.current = send(next).then((ok) => {
      inFlight.current = null
      if (ok && mounted.current) {
        if (pending.current) {
          again.current()
        } else {
          setState({ kind: 'saved' })
        }
      }
    })
  }, [send])

  const schedule = useCallback(
    (doc: CanvasDocument, title: string) => {
      if (!enabled) {
        return
      }
      pending.current = { doc, title }
      if (stopped.current) {
        return
      }
      setState({ kind: 'pending' })
      if (timer.current) {
        clearTimeout(timer.current)
      }
      timer.current = setTimeout(flush, AUTOSAVE_MS)
    },
    [enabled, flush],
  )

  useEffect(() => {
    again.current = flush
    refreshRef.current = refresh
  }, [flush, refresh])

  // Leaving the page sends what is still waiting (unless a conflict stopped saving), after the save in flight.
  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
      if (timer.current) {
        clearTimeout(timer.current)
        timer.current = null
      }
      const next = pending.current
      if (!next || stopped.current) {
        return
      }
      pending.current = null
      void (inFlight.current ?? Promise.resolve()).then(() => (stopped.current ? false : send(next)))
    }
  }, [send])

  return { state, schedule, flush, unsaved: () => pending.current }
}
