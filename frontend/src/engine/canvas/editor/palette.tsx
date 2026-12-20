import type { DragEvent } from 'react'

import { cn } from '../../../lib/utils'
import { nodeTypeLabels, nodeTypes, PALETTE_MIME, type CanvasNodeData, type CanvasNodeType, type PalettePayload } from './canvas-document'
import type { EditorAction } from './canvas-history'
import type { AgentRole } from '../../components/agent-roles'

/** A pack component the palette offers (FR-461: the pack's agents, flows and artefact templates). */
export interface CatalogItem {
  key: string
  title: string
}
export interface CatalogFlow extends CatalogItem {
  kind: string
  /** A debate's branch names (for `branchOutputs`). */
  branches: string[]
}
/**
 * FR-513, FR-515, FR-516, FR-618: what a rule is for: a check (validation, requirements, veto), a computation, a data
 * source or a template.
 */
export type CatalogRuleType = 'check' | 'compute' | 'fetch' | 'render'
/** FR-513: a rule of the pack, with where its page is (the host's route, so the engine stays route-agnostic). */
export interface CatalogRule extends CatalogItem {
  type: CatalogRuleType
  link: { to: string; params: Readonly<Record<string, string>> }
}
/** FR-569: an agent, with its role card's data when the host has it (the inspector shows the card). */
/** FR-618: an artefact template, with its format (a Render node writes only Markdown or text artefacts). */
export interface CatalogArtifact extends CatalogItem {
  format?: string
}
export interface CatalogAgent extends CatalogItem {
  role?: AgentRole
}
/** What the host pack has, for the palette and the inspector's choices. Pack-agnostic: the host fills it. */
export interface CanvasCatalog {
  agents: CatalogAgent[]
  artifacts: CatalogArtifact[]
  flows: CatalogFlow[]
  /**
   * FR-513, FR-515, FR-516 (M95): the pack's rules. The inspector offers the check rules for a node's validation,
   * requirements and veto, and the compute, fetch and render rules for Compute, Data source and Render nodes.
   */
  rules?: CatalogRule[]
}

interface Entry {
  id: string
  label: string
  name: string
  payload: PalettePayload
}

const itemClass =
  'w-full cursor-grab rounded-md border border-border bg-card px-3 py-1.5 text-left text-sm hover:bg-muted focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring'

/**
 * FR-461: the palette. Each item adds its node: drag it onto the canvas, or press Enter (or click) to place it next to
 * the selected node. A pack agent adds an Agent node using it, a flow a Flow node, an artefact template an Agent node
 * that produces it, and (FR-515, FR-516, FR-618) a compute, fetch or render rule a Compute, Data source or Render node
 * running it.
 */
export function Palette({ catalog, dispatch }: { catalog: CanvasCatalog; dispatch: (action: EditorAction) => void }) {
  const base: Entry[] = nodeTypes.map((type: CanvasNodeType) => ({ id: type, label: nodeTypeLabels[type], name: `Add ${nodeTypeLabels[type]} node`, payload: { nodeType: type } }))
  const groups: { title: string; entries: Entry[] }[] = [
    { title: 'Nodes', entries: base },
    {
      title: 'Agents',
      entries: catalog.agents.map((a) => ({ id: `agent-${a.key}`, label: a.title, name: `Add agent ${a.title}`, payload: { nodeType: 'agent', preset: { agent: a.key } } })),
    },
    {
      title: 'Flows',
      entries: catalog.flows.map((f) => ({ id: `flow-${f.key}`, label: f.title, name: `Add flow ${f.title}`, payload: { nodeType: 'flow', preset: { flow: f.key } } })),
    },
    {
      title: 'Compute rules',
      entries: (catalog.rules ?? [])
        .filter((r) => r.type === 'compute')
        .map((r) => ({ id: `compute-${r.key}`, label: r.title, name: `Add Compute node ${r.title}`, payload: { nodeType: 'compute', preset: { rule: r.key } } })),
    },
    {
      title: 'Data source rules',
      entries: (catalog.rules ?? [])
        .filter((r) => r.type === 'fetch')
        .map((r) => ({ id: `fetch-${r.key}`, label: r.title, name: `Add Data source node ${r.title}`, payload: { nodeType: 'fetch', preset: { rule: r.key } } })),
    },
    {
      title: 'Template rules',
      entries: (catalog.rules ?? [])
        .filter((r) => r.type === 'render')
        .map((r) => ({ id: `render-${r.key}`, label: r.title, name: `Add Render node ${r.title}`, payload: { nodeType: 'render', preset: { rule: r.key } } })),
    },
    {
      title: 'Artefact templates',
      entries: catalog.artifacts.map((t) => ({
        id: `artifact-${t.key}`,
        label: t.title,
        name: `Add an agent producing ${t.title}`,
        payload: { nodeType: 'agent', preset: { output: t.key } satisfies CanvasNodeData },
      })),
    },
  ]
  const add = (payload: PalettePayload) => {
    dispatch({ type: 'add-node', nodeType: payload.nodeType, ...(payload.preset ? { preset: payload.preset } : {}) })
  }
  return (
    <nav aria-label="Palette" className="flex flex-col gap-3">
      <h3 className="label text-muted-foreground">Palette</h3>
      {groups
        .filter((g) => g.entries.length > 0)
        .map((g) => (
          <div key={g.title} className="flex flex-col gap-1">
            <h4 className="text-xs font-medium text-muted-foreground">{g.title}</h4>
            <ul className="flex flex-col gap-1">
              {g.entries.map((entry) => (
                <li key={entry.id}>
                  <button
                    type="button"
                    draggable
                    aria-label={entry.name}
                    className={cn(itemClass)}
                    onDragStart={(e: DragEvent) => {
                      e.dataTransfer.setData(PALETTE_MIME, JSON.stringify(entry.payload))
                      e.dataTransfer.effectAllowed = 'copy'
                    }}
                    onClick={() => {
                      add(entry.payload)
                    }}
                  >
                    {entry.label}
                  </button>
                </li>
              ))}
            </ul>
          </div>
        ))}
    </nav>
  )
}
