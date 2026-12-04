import type { FlowGraph } from './flow-model'

const NODE_W = 180
const NODE_H = 40
const COL_GAP = 60
const ROW_GAP = 16

/** A label that fits a node (the full text is in the list below the drawing). */
const clip = (label: string) => (label.length > 24 ? `${label.slice(0, 23)}…` : label)

/**
 * FR-458: a small drawing of who speaks to whom, left to right, with the same arrows as a text list (the drawing is
 * decorative for assistive tech; the list is the accessible equivalent, SPEC §8).
 */
export function FlowDiagram({ graph }: { graph: FlowGraph }) {
  const rows = Math.max(1, ...graph.columns.map((c) => c.length))
  const height = rows * NODE_H + (rows - 1) * ROW_GAP
  const width = graph.columns.length * NODE_W + Math.max(0, graph.columns.length - 1) * COL_GAP
  const position = new Map<string, { x: number; y: number }>()
  graph.columns.forEach((column, c) => {
    const offset = (height - (column.length * NODE_H + (column.length - 1) * ROW_GAP)) / 2
    column.forEach((label, r) => {
      position.set(label, { x: c * (NODE_W + COL_GAP), y: offset + r * (NODE_H + ROW_GAP) })
    })
  })

  return (
    <div className="flex flex-col gap-3">
      {width > 0 && (
        <div className="overflow-x-auto">
          <svg aria-hidden="true" width={width + 8} height={height + 8} viewBox={`-4 -4 ${String(width + 8)} ${String(height + 8)}`} className="text-foreground">
            <defs>
              <marker id="flow-arrow" viewBox="0 0 10 10" refX="10" refY="5" markerWidth="6" markerHeight="6" orient="auto-start-reverse">
                <path d="M 0 0 L 10 5 L 0 10 z" fill="currentColor" />
              </marker>
            </defs>
            {graph.edges.map((edge, i) => {
              const a = position.get(edge.from)
              const b = position.get(edge.to)
              if (!a || !b) {
                return null
              }
              const forward = b.x > a.x
              const x1 = forward ? a.x + NODE_W : a.x + NODE_W / 2
              const y1 = forward ? a.y + NODE_H / 2 : a.y + NODE_H
              const x2 = forward ? b.x : b.x + NODE_W / 2
              const y2 = forward ? b.y + NODE_H / 2 : b.y + NODE_H
              const path = forward
                ? `M ${String(x1)} ${String(y1)} L ${String(x2)} ${String(y2)}`
                : `M ${String(x1)} ${String(y1)} C ${String(x1)} ${String(y1 + 40)}, ${String(x2)} ${String(y2 + 40)}, ${String(x2)} ${String(y2)}`
              return <path key={`${edge.from}->${edge.to}:${String(i)}`} d={path} fill="none" stroke="currentColor" strokeOpacity={0.5} markerEnd="url(#flow-arrow)" />
            })}
            {[...position.entries()].map(([label, p]) => (
              <g key={label}>
                <rect x={p.x} y={p.y} width={NODE_W} height={NODE_H} rx={8} className="fill-muted stroke-border" />
                <text x={p.x + NODE_W / 2} y={p.y + NODE_H / 2} dominantBaseline="middle" textAnchor="middle" className="fill-foreground text-xs">
                  {clip(label)}
                </text>
              </g>
            ))}
          </svg>
        </div>
      )}
      {graph.edges.length === 0 ? (
        <p className="text-sm text-muted-foreground">Choose the agents to see who speaks to whom.</p>
      ) : (
        <ul aria-label="Who speaks to whom" className="flex list-disc flex-col gap-1 pl-5 text-sm">
          {graph.edges.map((edge, i) => (
            <li key={`${edge.from}->${edge.to}:${String(i)}`}>
              {edge.from} → {edge.to}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
