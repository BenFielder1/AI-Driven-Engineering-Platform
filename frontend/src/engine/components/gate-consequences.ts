import type { GateConsequence } from '../../components/shared/gate-card'
import type { DefinitionGraph, GraphEdge, GraphNode, RunGate } from '../api/types'
import { PAYLOAD_KINDS } from '../constructs/gate-payload'

/**
 * FR-567: what each choice on an engine gate does, worded from the definition graph (FR-449) and the engine's decision
 * rules (backend `EngineRunControl.ApproveGateAsync`/`RejectGateAsync`, `EngineRunDriver.ExternalAction`):
 * - **A stage's entry gate.** The driver raises it when the run enters the stage. On a gate-only stage (graph node kind
 *   `gate`) approving passes the stage, so the stages its success edges lead to start; on any other stage approving
 *   starts that stage. Rejecting follows the stage's reject edge (`on_reject`) back to that stage, within its cap; without
 *   one, the run ends.
 * - **A gate the engine raised on a stage** (such as an escalation; its type is on no stage and it has no payload): approving runs
 *   the stage again; rejecting ends the run.
 * - **Tool approval** (FR-359): approving runs the call once; rejecting gives the agent the denial and the run goes on.
 * - **External action** (FR-360): approving sends the payload once; rejecting sends nothing and follows the stage's
 *   `on_reject`, or fails the stage (the run stays open for a retry).
 * - **Variant select** (FR-364): picking makes the variant the stage's output and the run goes on; rejecting ends the
 *   run (the pick isn't the stage's own entry gate).
 *
 * Returns `null` until the graph has loaded (the card then shows no consequences rather than a guess).
 */
export function gateConsequences(gate: Pick<RunGate, 'type' | 'stageId' | 'payload'>, graph: DefinitionGraph | undefined): GateConsequence[] | null {
  if (!graph) {
    return null
  }
  const node = stageNode(graph, gate)
  const declared = graph.nodes.some((n) => n.gate?.type === gate.type)
  const stage = node ? quoted(node.title) : 'the stage'
  const rework = node ? rejectEdge(graph, node.id) : undefined
  const reworkTarget = rework ? graph.nodes.find((n) => n.id === rework.target) : undefined

  switch (gate.payload?.kind) {
    case PAYLOAD_KINDS.toolCall:
      return [
        { action: 'Approve', text: 'Approve runs this tool call once, and the agent carries on.' },
        { action: 'Reject', text: 'Reject tells the agent the call was denied. The tool isn’t run, and the run carries on.' },
      ]
    case PAYLOAD_KINDS.externalHandler:
      return [
        { action: 'Approve', text: 'Approve sends exactly this payload, once.' },
        {
          action: 'Reject',
          text: reworkTarget
            ? `Reject sends nothing and takes the run back to ${quoted(reworkTarget.title)}.`
            : `Reject sends nothing, and ${stage} fails. The run stays open, so the stage can be retried.`,
        },
      ]
    case PAYLOAD_KINDS.variantSelect:
      return [
        { action: 'Pick', text: `Picking a variant makes it the output of ${stage}, and ${afterStage(graph, node)}.` },
        { action: 'Reject', text: ENDS_REJECTED },
      ]
    default:
      break
  }

  // A gate no stage declares (and with no payload) is one the engine raised on the stage (such as an escalation). The engine
  // rejects it by ending the run, and approving it runs the stage again (the pack's names stay out of src/engine, FR-305).
  if (!declared) {
    return [
      { action: 'Approve', text: `Approve runs ${stage} again.` },
      { action: 'Reject', text: ENDS_REJECTED },
    ]
  }

  const approve = node?.kind === 'gate' ? `Approve ${startsNext(graph, node)}` : `Approve starts ${stage}.`
  return [
    { action: 'Approve', text: approve },
    { action: 'Reject', text: reworkTarget ? rejectText(reworkTarget, rework) : ENDS_REJECTED },
  ]
}

/** FR-567: the spec's words when a rejection has nowhere to go (the engine records the run as failed). */
export const ENDS_REJECTED = 'Reject ends the run as rejected.'

const quoted = (title: string) => `“${title}”`

/** The top-level node of the gate's stage: by its stage id, else the node that declares a gate of its type. */
function stageNode(graph: DefinitionGraph, gate: Pick<RunGate, 'type' | 'stageId'>): GraphNode | undefined {
  const stageId = gate.stageId
  return (
    (stageId ? graph.nodes.find((n) => n.id === stageId) : undefined) ??
    (stageId ? graph.nodes.find((n) => n.stageId === stageId && n.groupId == null) : undefined) ??
    graph.nodes.find((n) => n.gate?.type === gate.type)
  )
}

const rejectEdge = (graph: DefinitionGraph, nodeId: string) => graph.edges.find((e) => e.source === nodeId && e.kind === 'reject')

/** The nodes a node's success edges lead to, in graph order. */
function successors(graph: DefinitionGraph, node: GraphNode): GraphNode[] {
  const targets = new Set(graph.edges.filter((e) => e.source === node.id && e.kind === 'success').map((e) => e.target))
  return graph.nodes.filter((n) => targets.has(n.id))
}

function joinTitles(nodes: readonly GraphNode[]): string {
  const titles = nodes.map((n) => quoted(n.title))
  return titles.length <= 1 ? (titles[0] ?? '') : `${titles.slice(0, -1).join(', ')} and ${titles[titles.length - 1] ?? ''}`
}

/** "starts “Track the application”." or "finishes the run." from a gate-only stage's success edges. */
function startsNext(graph: DefinitionGraph, node: GraphNode): string {
  const next = successors(graph, node)
  const stages = next.filter((n) => n.kind !== 'end')
  if (stages.length > 0) {
    return `starts ${joinTitles(stages)}.`
  }
  return next.length > 0 ? 'finishes the run.' : 'lets the run carry on.'
}

function afterStage(graph: DefinitionGraph, node: GraphNode | undefined): string {
  if (!node) {
    return 'the run carries on'
  }
  const stages = successors(graph, node).filter((n) => n.kind !== 'end')
  return stages.length > 0 ? `${joinTitles(stages)} starts` : 'the run finishes'
}

/**
 * The rework sentence: back to the target stage, and, with a cap (`max_iterations` counts the target's entries), when the
 * run ends instead.
 */
function rejectText(target: GraphNode, edge: GraphEdge | undefined): string {
  const back = `Reject sends the run back to ${quoted(target.title)} for rework.`
  const cap = edge?.maxIterations
  if (cap != null) {
    return `${back} Once ${quoted(target.title)} has run ${String(cap)} ${cap === 1 ? 'time' : 'times'}, a rejection ends the run.`
  }
  return edge?.maxIterationsSetting ? `${back} A rejection past the pack’s ${edge.maxIterationsSetting} limit ends the run.` : back
}
