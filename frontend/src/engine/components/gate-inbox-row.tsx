import type { ReactNode } from 'react'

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
import { GateDescription } from './gate-description'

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
  return { definition: definition.data, pending: !definition.data && !definition.isError && !(run.isError && !current) }
}

export function GateInboxRow({
  item,
  pipelines,
  links,
  cannotDecideNote,
  onDecide,
}: {
  item: GateInboxItem
  pipelines: readonly PipelineSummary[] | undefined
  links: GateInboxLinks
  /** Shown instead of the actions on a stage gate the user may not decide (`canDecide` false). */
  cannotDecideNote: string
  /** `choice` is the picked variant of a variant_select gate (FR-364). */
  onDecide: (action: 'approve' | 'reject', definition: PipelineDefinition | undefined, choice?: string) => void
}) {
  const { gate } = item
  const { definition, pending } = useRowDefinition(item, pipelines)
  const title = gateTitle(item, definition)
  const titleId = `gate-inbox-${gate.id}`
  const artifactLabel = gate.artifactKey
    ? `${definitionLabels(definition).artifact(gate.artifactKey)}${gate.artifactVersion === null ? '' : ` v${String(gate.artifactVersion)}`}`
    : null
  const artifactLink = artifactLabel ? links.artifact(item, artifactLabel) : null
  const runLink = links.run(item, 'Open run')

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
    <li
      aria-labelledby={titleId}
      data-testid="gate-inbox-row"
      className="flex flex-col gap-3 py-4 first:pt-0 last:pb-0 sm:flex-row sm:items-start sm:justify-between"
    >
      <div className="flex min-w-0 flex-col gap-1 text-sm">
        <div className="flex flex-wrap items-center gap-2">
          <h2 id={titleId} className="text-base font-semibold">
            {title}
          </h2>
          <StatusWord status={gateStatus(gate.status, inboxCanAct(item))} />
          {kindLabel && <Badge tone="info">{kindLabel}</Badge>}
          {gate.overdue && <Badge tone="warning">Overdue</Badge>}
        </div>
        {/* §7, FR-405: the gate's reviewer copy from its definition, as plain text. */}
        {gate.description && <GateDescription text={gate.description} />}
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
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
          {artifactLabel && (
            <>
              <dt className="text-muted-foreground">Artifact</dt>
              <dd className="min-w-0 break-words">{artifactLink ?? artifactLabel}</dd>
            </>
          )}
          <dt className="text-muted-foreground">Waiting</dt>
          <dd>
            <time dateTime={gate.createdAt} title={formatDateTime(gate.createdAt)}>
              {formatAge(gate.createdAt)}
            </time>
          </dd>
        </dl>
        {payload && (
          <div className="mt-2">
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
          </div>
        )}
      </div>
      {/* The action area keeps its size while the definition loads, so the row doesn't jump. */}
      <div className="flex min-h-9 shrink-0 flex-wrap items-start gap-2 sm:min-w-44 sm:justify-end">{actions}</div>
    </li>
  )
}
