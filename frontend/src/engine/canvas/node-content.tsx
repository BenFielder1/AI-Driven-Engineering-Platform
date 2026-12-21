import { Lock } from 'lucide-react'

import { Badge } from '../../components/ui/badge'
import type { GraphNode } from '../api/types'
import { StatusWord } from '../../components/shared/status-badge'
import { stageStatus } from '../../lib/status'
import { useGraphBuiltIns } from './built-in-names'
import { gateText, isBuiltInNode, nodeGateStatus, nodeKindText, nodeStateLabels, type NodeRunData } from './node-state'

const entries = (n: number) => (n === 1 ? 'Entered once' : `Entered ${String(n)} times`)

/** FR-450: a node's name for assistive technology: title, what it is, its state, entries and gate. */
export function nodeLabel(node: GraphNode, data: NodeRunData | null, builtIns: ReadonlySet<string> = new Set()): string {
  const parts = [node.title, nodeKindText(node, builtIns)]
  if (data) {
    parts.push(nodeStateLabels[data.state])
    if (data.iterations > 0) {
      parts.push(entries(data.iterations))
    }
  }
  if (data?.gate) {
    // FR-565: the gate's §4.127 word ("Waiting for you" only for a viewer who can decide it).
    parts.push(`gate ${data.gate.title}: ${nodeGateStatus(data.gate).word}`)
  } else if (node.gate) {
    parts.push(gateText(node) ?? '')
  }
  return parts.filter(Boolean).join(', ')
}

/**
 * FR-450: what a node shows, in the graph and in its list alternative alike: its title, what it is, and (in a run) its
 * state, how often its stage was entered and its pending gate. A stage's gate shows as a badge on it (§4.106).
 */
export function NodeContent({ node, data, compact = false }: { node: GraphNode; data: NodeRunData | null; compact?: boolean }) {
  // FR-556, FR-565: in a run, the stage's gate shows with its §4.127 word and style; otherwise the definition's gate.
  const runGate = data?.gate ?? null
  const gate = runGate ? null : gateText(node)
  // FR-622: a stage bound to an official built-in is a locked part.
  const builtIns = useGraphBuiltIns()
  const locked = isBuiltInNode(node, builtIns)
  return (
    <span className="flex min-w-0 flex-col gap-1 text-left" data-built-in={locked ? node.handler : undefined}>
      <span className={compact ? 'truncate text-sm font-medium' : 'break-words text-sm font-medium'}>{node.title}</span>
      <span className="flex min-w-0 items-center gap-1 truncate text-xs text-muted-foreground">
        {locked && <Lock aria-hidden className="size-3 shrink-0" />}
        {nodeKindText(node, builtIns)}
        {node.isFollowUp ? ' · follow-up' : ''}
      </span>
      {(data !== null || gate !== null || runGate !== null) && (
        <span className="flex flex-wrap items-center gap-1">
          {/* FR-565: the §4.127 word and style (Running pulses). */}
          {data && <StatusWord status={stageStatus(data.state)} />}
          {data && data.iterations > (compact ? 1 : 0) && (
            <span className="text-xs tabular-nums text-muted-foreground" title={entries(data.iterations)}>
              {compact ? `×${String(data.iterations)}` : entries(data.iterations)}
            </span>
          )}
          {gate && <Badge tone="neutral">{gate}</Badge>}
          {runGate && (
            <span className="flex min-w-0 flex-wrap items-center gap-1" data-testid="node-gate">
              <span className="text-xs text-muted-foreground" title={`Gate: ${runGate.title}`}>
                {compact ? 'Gate' : `Gate: ${runGate.title}`}
              </span>
              <StatusWord status={nodeGateStatus(runGate)} />
            </span>
          )}
        </span>
      )}
    </span>
  )
}
