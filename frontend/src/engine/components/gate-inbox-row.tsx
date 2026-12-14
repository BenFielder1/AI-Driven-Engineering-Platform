import type { ReactNode } from 'react'

import { GateCard } from '../../components/shared/gate-card'
import { gateCardId } from './gate-anchor'
import { StatusWord } from '../../components/shared/status-badge'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { usePipelineDefinition, usePipelineRun } from '../api/hooks'
import type { GateInboxItem, PipelineDefinition, PipelineSummary } from '../api/types'
import { GatePayloadView, knownPayload, PAYLOAD_KINDS, payloadKindLabel } from '../constructs/gate-payload'
import { formatAge } from '../format'
import { formatDateTime } from '../../lib/format'
import { gateStatus } from '../../lib/status'
import { definitionLabels } from '../labels'
import type { GateDecisionCopy } from './gate-decision'
import { GateDescription } from './gate-description'
import { EngineGateWhy } from './run-why-panel'
import { useGateConsequences } from './use-gate-consequences'

/** The host's routing for the inbox (FR-304: the engine has no routes of its own). */
export interface GateInboxLinks {
  /** A link to the gate's project, labelled `label` (gates the inbox can't decide are decided there). */
  project: (item: GateInboxItem, label: string) => ReactNode
  /** A link to the gated artifact labelled `label`, or null when the host has no page for it (the label shows as text). */
  artifact: (item: GateInboxItem, label: string) => ReactNode
  /**
   * 1.0.0 FR-448: a link to the gate's run labelled `label` (the run page in its project or app), or null while the host
   * can't tell where it lives (nothing shows).
   */
  run: (item: GateInboxItem, label: string) => ReactNode
}

/**
 * A gate the inbox can decide with approve / reject: its type is declared on a stage of the run's definition. Other
 * gates (raised by a guard, such as an escalation, which needs a decision only the project page offers) link to the
 * project, as their notifications do.
 */
export function isStageGate(item: GateInboxItem, definition: PipelineDefinition | undefined): boolean {
  return definition?.stages.some((s) => s.gate?.type === item.gate.type) ?? false
}

/**
 * FR-364: a gate the inbox decides: a stage gate, or an engine-raised gate with a payload (tool approval, external
 * action, variant select), which show what they ask for on the card.
 */
export function isDecidableHere(item: GateInboxItem, definition: PipelineDefinition | undefined): boolean {
  return isStageGate(item, definition) || knownPayload(item.gate) !== null
}

/**
 * FR-565, §4.127 "can act": the viewer's role may decide the gate (`canDecide`, the decision endpoints' rule). An app's
 * gate is decided by the app through the consumer API, not in the UI, so it never reads "Waiting for you" here.
 */
export function inboxCanAct(item: GateInboxItem): boolean {
  return item.canDecide && item.projectKind !== 'app'
}

/** The gate's title (from the run, which takes it from the definition), with the definition's fallback. */
export function gateTitle(item: GateInboxItem, definition: PipelineDefinition | undefined): string {
  return definitionLabels(definition, [item.gate]).gate(item.gate.id, item.gate.type)
}

/**
 * The definition the gate's run is pinned to (its run's hash); the pipeline's current definition when the run can't
 * load. `pending` until known, so the row doesn't offer actions it may have to take back.
 */
function useRowDefinition(item: GateInboxItem, pipelines: readonly PipelineSummary[] | undefined) {
  const run = usePipelineRun(item.gate.runId)
  const current = pipelines?.find((p) => p.id === item.pipelineId)?.hash
  const hash = run.data?.definitionHash ?? (run.isError ? current : undefined)
  const definition = usePipelineDefinition(item.pipelineId, hash)
  return { definition: definition.data, hash, pending: !definition.data && !definition.isError && !(run.isError && !current) }
}

/**
 * FR-307, FR-567: one gate in the inbox as a gate card: its title and status, what it decides on (the artefact and
 * version, linked where the host has a page for it), its project, pipeline, run and waiting time, what each choice does
 * (the host's lifecycle words for SDLC gates, else the definition graph), the Why panel, and the decide controls.
 */
export function GateInboxRow({
  item,
  pipelines,
  links,
  cannotDecideNote,
  copy,
  onDecide,
}: {
  item: GateInboxItem
  pipelines: readonly PipelineSummary[] | undefined
  links: GateInboxLinks
  /** Shown instead of the actions on a stage gate the user may not decide (`canDecide` false). */
  cannotDecideNote: string
  /** The host's words for what approving and rejecting do (the SDLC lifecycle's), if it has any. */
  copy?: GateDecisionCopy
  /** `choice` is the picked variant of a variant_select gate (FR-364). */
  onDecide: (action: 'approve' | 'reject', definition: PipelineDefinition | undefined, choice?: string) => void
}) {
  const { gate } = item
  const { definition, hash, pending } = useRowDefinition(item, pipelines)
  const title = gateTitle(item, definition)
  const titleId = `gate-inbox-${gate.id}`
  const artifactLabel = gate.artifactKey
    ? `${definitionLabels(definition).artifact(gate.artifactKey)}${gate.artifactVersion === null ? '' : ` v${String(gate.artifactVersion)}`}`
    : null
  const artifactLink = artifactLabel ? links.artifact(item, artifactLabel) : null
  const runLink = links.run(item, 'Open run')
  const consequences = useGateConsequences(gate, item.pipelineId, hash, copy)

  const payload = knownPayload(gate)
  const kindLabel = payloadKindLabel(gate)
  // A variant select is approved by picking a variant on its card; the action area keeps only Reject.
  const picks = payload?.kind === PAYLOAD_KINDS.variantSelect
  const decidable = !pending && item.canDecide && isDecidableHere(item, definition)

  let actions: ReactNode
  if (pending) {
    actions = <span aria-hidden className="block h-9 w-44 rounded-md bg-muted motion-safe:animate-pulse" data-testid="gate-inbox-actions-loading" />
  } else if (!isDecidableHere(item, definition)) {
    actions = links.project(item, 'Open project')
  } else if (!item.canDecide) {
    actions = <p className="max-w-56 text-sm text-muted-foreground">{cannotDecideNote}</p>
  } else {
    actions = (
      <>
        {!picks && (
          <Button
            aria-describedby={titleId}
            onClick={() => {
              onDecide('approve', definition)
            }}
          >
            Approve
          </Button>
        )}
        <Button
          variant="danger"
          aria-describedby={titleId}
          onClick={() => {
            onDecide('reject', definition)
          }}
        >
          Reject
        </Button>
      </>
    )
  }

  return (
    <GateCard
      titleId={titleId}
      title={title}
      headingLevel={2}
      testId="gate-inbox-row"
      anchorId={gateCardId(gate.id)}
      badges={
        <>
          <StatusWord status={gateStatus(gate.status, inboxCanAct(item))} />
          {kindLabel && <Badge tone="info">{kindLabel}</Badge>}
          {gate.overdue && <Badge tone="warning">Overdue</Badge>}
        </>
      }
      decides={artifactLabel ? (artifactLink ?? <span className="font-medium">{artifactLabel}</span>) : undefined}
      // §7, FR-405: the gate's reviewer copy from its definition, as plain text.
      description={gate.description ? <GateDescription text={gate.description} /> : undefined}
      facts={
        <>
          <dt className="text-muted-foreground">Project</dt>
          <dd className="min-w-0 break-words">{item.projectName}</dd>
          <dt className="text-muted-foreground">Pipeline</dt>
          <dd className="min-w-0 break-words">{item.pipelineTitle}</dd>
          {runLink !== null && (
            <>
              <dt className="text-muted-foreground">Run</dt>
              <dd className="min-w-0">{runLink}</dd>
            </>
          )}
          <dt className="text-muted-foreground">Waiting</dt>
          <dd>
            <time dateTime={gate.createdAt} title={formatDateTime(gate.createdAt)}>
              {formatAge(gate.createdAt)}
            </time>
          </dd>
        </>
      }
      consequences={consequences}
      payload={
        payload && (
          <GatePayloadView
            gate={gate}
            definition={definition}
            onPick={
              decidable && picks
                ? (choice) => {
                    onDecide('approve', definition, choice)
                  }
                : undefined
            }
          />
        )
      }
      why={<EngineGateWhy gate={gate} definition={definition} label={title} />}
      // The action area keeps its size while the definition loads, so the row doesn't jump.
      actions={actions}
    />
  )
}
